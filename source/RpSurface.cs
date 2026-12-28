using System;
using System.Numerics;
using Aftertouch.Render;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using SlappyProps;
using static GrabbySlappy.SurfaceSpots;

namespace GrabbySlappy;

/// <summary>What to look at. At: on the screen, 0 to 1 each way. Radius: how far round, as a share of the screen's height. Near: the world near there.
/// Through: what's seen is turned back into the world with it.</summary>
internal sealed record SurfaceWish(Vector2 At, float Radius, Vector3 Near, long Asked, Matrix4x4? Through) : IOverlayFrame {
    public (Vector2 At, float Radius)? Wide { get; init; }
    /// <summary>(ms) One look does for that long. None: one each frame.</summary>
    public int Every { get; init; }
    long IOverlayFrame.At => Asked;
    IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through };
}
/// <summary>Timestamped depth-buffer patch returned from the GPU for inspecting real-world surfaces when placing RP props.</summary>
internal sealed record SurfaceSeen(DepthPatch Patch, long At);

/// <summary>A prop's spot by the places that were seen: is it flat, is there room, does it go on far enough. No game in it.</summary>
internal static class SurfaceSpots {
    internal enum Spot { Good, NotFlat, Edge, Crowded, Nothing }

    private static readonly Vector2[] Eighths = { new(1, 0), new(.70711f, .70711f), new(0, 1), new(-.70711f, .70711f), new(-1, 0), new(-.70711f, -.70711f), new(0, -1), new(.70711f, -.70711f) };
    private const float SpotLevel = .93f, SpotEven = .008f;      // (how upright the surface's normal; how far off its plane anything under the foot can be, m)

    /// <summary>Whether a foot that big stands there. places: the patch, row by row. own: what's the prop itself, not what it stands on.</summary>
    internal static Spot SurfaceAt(Vector3?[] places, int side, float foot, out Vector3 spot, Func<Vector3, bool>? own = null, Vector3? at = null, Vector3 eye = default) {
        spot = default;
        Vector3? middle = at;
        for(var r = 0; r < 3 && middle == null; r++) {
            // (between the four in the middle - at something's edge, what's in front)
            var sum = Vector3.Zero;
            var n = 0;
            for(var y = side / 2 - 1 - r; y <= side / 2 + r; y++) for(var x = side / 2 - 1 - r; x <= side / 2 + r; x++) {
                if(places[y * side + x] is not { } p || own?.Invoke(p) == true) continue;
                if(middle == null || Vector3.DistanceSquared(p, eye) < Vector3.DistanceSquared(middle.Value, eye)) middle = p;
                sum += p;
                n++;
            }
            if(r == 0 && n == 4 && Vector3.Distance(sum / 4, middle!.Value) < foot) middle = sum / 4;
        }
        if(middle is not { } from) return Spot.Nothing;
        spot = from;
        var level_ = Level(places, side);
        var first = Foot(places, level_, from, foot, own, eye, out var on);
        if(first == Spot.Good) { spot = on; return Spot.Good; }
        if(at != null) return first;
        // (half over an edge, or up against something: as little to a side as lets it stand)
        // (nothing it could stand on here: a cupboard's front, a wall)
        if(Array.TrueForAll(level_, l => !l)) return Spot.NotFlat;
        foreach(var far in new[] { .35f, .7f, 1.05f, 1.4f }) {
            Vector3? best = null;
            var most = float.MaxValue;
            for(var i = 0; i < 12; i++) {
                var (s, c) = MathF.SinCos(i * MathF.Tau / 12);
                var there = from + new Vector3(c, 0, s) * (foot * far);
                if(Height(places, there, foot * .4f, own) is not { } level || MathF.Abs(level - from.Y) > .03f) continue;
                if(Foot(places, level_, there with { Y = level }, foot, own, eye, out var stands) != Spot.Good) continue;
                var off = Vector3.DistanceSquared(stands, from);
                if(off < most) (best, most) = (stands, off);
            }
            if(best is { } found) { spot = found; return Spot.Good; }
        }
        return first;
    }

    internal static float? Height(Vector3?[] places, Vector3 at, float within, Func<Vector3, bool>? own) {
        float? level = null;
        var least = within * within;
        foreach(var place in places) {
            if(place is not { } p || own?.Invoke(p) == true) continue;
            var off = new Vector2(p.X - at.X, p.Z - at.Z).LengthSquared();
            if(off < least) (least, level) = (off, p.Y);
        }
        return level;
    }

    /// <summary>Which of them face up, by those round them: a cupboard's front isn't part of its top.</summary>
    internal static bool[] Level(Vector3?[] places, int side) {
        const int by = 3;
        var level = new bool[places.Length];
        for(var y = 0; y < side; y++) for(var x = 0; x < side; x++) {
            Vector3? P(int i, int j) => places[Math.Clamp(j, 0, side - 1) * side + Math.Clamp(i, 0, side - 1)];
            if(P(x - by, y) is not { } a || P(x + by, y) is not { } b || P(x, y - by) is not { } c || P(x, y + by) is not { } d) continue;
            var n = Vector3.Cross(b - a, d - c);
            level[y * side + x] = MathF.Abs(n.Y) > .7f * n.Length();
        }
        return level;
    }

    internal static Spot Foot(Vector3?[] places, bool[] up, Vector3 at, float foot, Func<Vector3, bool>? own, Vector3 eye, out Vector3 on) {
        on = at;
        // the plane under it: least squares, of what's under its foot and near its height
        double n = 0, sx = 0, sz = 0, sy = 0, xx = 0, xz = 0, zz = 0, xy = 0, zy = 0;
        var even = MathF.Min(SpotEven, foot * .2f);
        int under = 0, above = 0, below = 0;
        var itself = 0;
        for(var k = 0; k < places.Length; k++) {
            if(places[k] is not { } p) continue;
            float x = p.X - at.X, z = p.Z - at.Z, y = p.Y - at.Y;
            var far = MathF.Sqrt(x * x + z * z);
            if(far > foot * 1.15f || MathF.Abs(y) > .25f) continue;
            if(own?.Invoke(p) == true) { itself++; under++; continue; }
            under++;
            if(y > .025f + far * .4f) { above++; continue; }
            if(y < -.025f - far * .4f) { below++; continue; }
            if(!up[k]) continue;
            n++; sx += x; sz += z; sy += y; xx += x * x; xz += x * z; zz += z * z; xy += x * y; zy += z * y;
        }
        if(under < 6) return Spot.Nothing;
        if(n < 6) return itself > 0 && above + below == 0 ? Spot.Good : Spot.NotFlat;
        // (one or two that stick out are a pixel at something's edge, seen in front of it)
        if(above > under * .10f) return Spot.Crowded;
        if(below > under * .10f) return Spot.Edge;
        double mx = sx / n, mz = sz / n, my = sy / n, a = xx / n - mx * mx, b = xz / n - mx * mz, d = zz / n - mz * mz, e = xy / n - mx * my, f = zy / n - mz * my, det = a * d - b * b;
        if(det < 1e-14) return Spot.NotFlat;
        double gx = (e * d - f * b) / det, gz = (f * a - e * b) / det, level = my - gx * mx - gz * mz;
        if(1 / Math.Sqrt(1 + gx * gx + gz * gz) < SpotLevel) return Spot.NotFlat;
        var uneven = 0;
        // (how far what it stands on goes on, each eighth of the way round. By what's seen a little further off too: from low down there are few places close by)
        Span<float> goes = stackalloc float[8];
        goes.Clear();
        for(var k = 0; k < places.Length; k++) {
            if(!up[k] || places[k] is not { } p || own?.Invoke(p) == true) continue;
            float x = p.X - at.X, z = p.Z - at.Z, y = p.Y - at.Y;
            var far = x * x + z * z;
            if(far > 6.25f * foot * foot) continue;
            var off = Math.Abs(y - level - gx * x - gz * z);
            if(off < even) for(var i = 0; i < 8; i++) {
                var (c, s) = (Eighths[i].X, Eighths[i].Y);
                var along = x * c + z * s;
                if(along > goes[i] && MathF.Abs(z * c - x * s) < foot * .15f + along * .42f) goes[i] = along;
            }
            if(far <= foot * foot && MathF.Abs(y) <= .025f + .4f * MathF.Sqrt(far) && off > even) uneven++;
        }
        var held = true;
        for(var i = 0; i < 8; i++) {
            var (c, s) = (Eighths[i].X, Eighths[i].Y);
            // (slid along: what's behind itself isn't seen)
            if(goes[i] < foot * .85f && !(own != null && Behind(on + new Vector3(c, 0, s) * foot, eye, own))) held = false;
        }
        on = at with { Y = at.Y + (float)level };
        if(!held) return Spot.Edge;
        return uneven > n * .12 ? Spot.NotFlat : Spot.Good;
    }

    internal static bool Behind(Vector3 place, Vector3 eye, Func<Vector3, bool> own) {
        var way = SafeNormal(eye - place, Vector3.UnitY);
        for(var i = 1; i < 90; i++) if(own(place + way * (i * .006f))) return true;
        return false;
    }

    /// <summary>How far out from its middle a prop stands on something.</summary>
    internal static float RpFoot(PropRig rig, float size) {
        if(rig.Box.Length != 6) return .03f;
        var wide = MathF.Min(rig.Box[3] - rig.Box[0], rig.Lies ? rig.Box[5] - rig.Box[2] : rig.Box[4] - rig.Box[1]) / 2;
        return Math.Clamp(wide * size * .8f, .012f, .04f);
    }

    internal static float RpWide(Prop p) => p.Rig.Box.Length == 6 ? MathF.Max(p.Rig.Box[3] - p.Rig.Box[0], p.Rig.Lies ? p.Rig.Box[5] - p.Rig.Box[2] : p.Rig.Box[4] - p.Rig.Box[1]) / 2 * p.Size : .05f;
    internal static float RpTall(Prop p) => p.Rig.Box.Length == 6 ? (p.Rig.Lies ? p.Rig.Box[4] - p.Rig.Box[1] : p.Rig.Box[5] - p.Rig.Box[2]) * p.Size : .2f;
}

// Where a prop can be put down: on whatever's seen under the mouse, walked into or not. From the scene's own depth (Aftertouch's
// DepthProbe), a small patch of it round the mouse; the game's collision only where that says nothing.
/// <param name="overlay">Who looks.</param>
/// <param name="picture">Whether looking has just failed.</param>
/// <param name="GhostHostReady">May it be looked now. (ms; the gate's name, tests/OverlayGate goes by it)</param>
/// <param name="RpSpotUnder">By the game's collision.</param>
internal sealed class SurfaceLook(Overlay overlay, OverlayGate picture, Func<long, PictureFor, bool> GhostHostReady, SurfaceLook.Under RpSpotUnder, StandIns standIns) {
    internal delegate bool Under(Vector2 mouse, out Vector3 spot);
    private (DepthPatch? Patch, long For, Spot How, Vector3 At) done;
    internal bool Rests => picture.Looks.On(Environment.TickCount64);   // (looking failed a moment ago: by the game's collision for a while)
    /// <summary>(metres to what was seen last: how much of the screen a prop's foot is)</summary>
    internal float HowFar { get; private set; } = 3;
    /// <summary>That was seen in the middle of a look, from there.</summary>
    internal void Saw(Vector3 camera, Vector3 m) => HowFar = Math.Clamp(Vector3.Distance(camera, m), .4f, 12);

    /// <summary>The spot under the mouse for a prop. Why not, if it can't: what to say. slid: one that's down already, along what it's on.</summary>
    internal bool SpotFor(Vector2 mouse, Vector3 rootAt, Prop p, bool slid, out Vector3 spot, out string why) {
        why = string.Empty;
        var view = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
        var foot = RpFoot(p.Rig, p.Size);
        var now = Environment.TickCount64;
        // (Shift: by the game's collision, as for a glass table - what's seen there is what's behind it)
        if(!Rests && !Dalamud.Bindings.ImGui.ImGui.GetIO().KeyShift && GhostHostReady(now, PictureFor.Look) && view.Size.Y > 1 && RpViewNow() is { } through) {
            // (a prop's foot and twice that round it)
            var tall = new Vector3(through.M12, through.M22, through.M32).Length() / 2;
            overlay.Show(OverlayLayer.Surface, new SurfaceWish((mouse - view.Pos) / view.Size, Math.Clamp(foot * 2.6f * tall / MathF.Max(HowFar, .4f), .012f, .12f), rootAt, now, OverlayView()));
            if(overlay.Seen is { } seen && now - seen.At < 300 && CameraPosition(out var camera) && SaidOf(seen.Patch, camera, p, slid, now, out spot, out why) is { } can) return can;
        }
        var flat = RpSpotUnder(mouse, out spot);
        if(!flat) why = "That isn't flat enough.";
        return flat;
    }

    /// <summary>What a look says of a prop there. Null: nothing was seen to go by.</summary>
    internal bool? SaidOf(DepthPatch patch, Vector3 camera, Prop p, bool slid, long now, out Vector3 spot, out string why) {
        const int middle = DepthProbe.Side / 2;
        // (from where the camera is now, that look gone through already or not)
        if(patch[middle, middle] is { } m) Saw(camera, m);
        // (worked out once for each look, not each frame)
        if(!ReferenceEquals(done.Patch, patch) || done.For != p.Id) done = (patch, p.Id, SpotIn(patch, camera, p, slid, out spot), spot);
        (var how, spot) = (done.How, done.At);
        why = how switch { Spot.NotFlat => "That isn't flat enough.", Spot.Edge => "Too close to the edge.", Spot.Crowded => "Something's in the way.", _ => string.Empty };
        if(how == Spot.Nothing) return null;
        if(how == Spot.Good && OnSomeoneNow(spot, now)) why = "Not on someone.";
        return why.Length == 0;
    }

    private readonly Vector3?[] places = new Vector3?[DepthProbe.Side * DepthProbe.Side];   // (a look's, while it's gone through)

    private Spot SpotIn(DepthPatch patch, Vector3 camera, Prop p, bool slid, out Vector3 spot) {
        const int side = DepthProbe.Side;
        for(var y = 0; y < side; y++) for(var x = 0; x < side; x++) places[y * side + x] = patch[x, y];
        var foot = RpFoot(p.Rig, p.Size);
        Func<Vector3, bool>? own = null;
        Vector3? at = null;
        if(slid) {
            // (itself, seen there: not what it stands on. It goes along at its own height)
            var (put, wide, high) = (p.PutAt, MathF.Max(foot * 1.3f, RpWide(p) + .01f), RpTall(p) + .02f);
            own = q => q.Y > put.Y + .004f && q.Y < put.Y + high && new Vector2(q.X - put.X, q.Z - put.Z).Length() < wide;
            if(places[side / 2 * side + side / 2] is { } on && on - camera is var way && way.Y < -.02f * way.Length()) at = camera + way * ((put.Y - camera.Y) / way.Y);
        }
        return SurfaceAt(places, side, foot, out spot, own, at, camera);
    }

    private const long SomeoneFor = 100;                         // (ms: people walk)
    private const float SomeoneNear = .01f;                      // (m: a look wavers by less, the mouse at rest)
    private (Vector3 At, long Asked, bool Is) someone;
    /// <summary>...as asked for a spot right there, a moment ago at most.</summary>
    private bool OnSomeoneNow(Vector3 spot, long now) {
        if(now - someone.Asked >= SomeoneFor || Vector3.DistanceSquared(spot, someone.At) > SomeoneNear * SomeoneNear) someone = (spot, now, OnSomeone(spot));
        return someone.Is;
    }

    /// <summary>On a player, an NPC, a pet: it'd hang in the air once they've gone.</summary>
    private bool OnSomeone(Vector3 spot) {
        foreach(var who in Objects) {
            if(who.ObjectKind is not (ObjectKind.Pc or ObjectKind.BattleNpc or ObjectKind.EventNpc or ObjectKind.Companion or ObjectKind.Mount) || Vector3.DistanceSquared(who.Position, spot) > 16) continue;
            if(!standIns.IsOne(who.Address) && NearBones(who.Address, spot, .09f)) return true;
        }
        return false;
    }

    /// <summary>That near a bone of theirs, as they are now.</summary>
    internal static unsafe bool NearBones(nint who, Vector3 spot, float within) {
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase || ModelPose((nint)draw, out var skeleton) is var pose && pose == null) return false;
        var root = skeleton->Transform;
        var (at, turn, scale) = ((Vector3)root.Position, (Quaternion)root.Rotation, (Vector3)root.Scale);
        var bones = Math.Min(pose->Skeleton->ParentIndices.Length, pose->ModelPose.Length);
        Vector3 Bone(int i) { var b = pose->ModelPose[i].Translation; return at + Vector3.Transform(new Vector3(b.X, b.Y, b.Z) * scale, turn); }
        for(var i = 1; i < bones; i++) {
            var parent = pose->Skeleton->ParentIndices[i];
            if(parent < 0) continue;
            Vector3 a = Bone(parent), b = Bone(i);
            if(a.Y > spot.Y + within && b.Y > spot.Y + within || a.Y < spot.Y - within && b.Y < spot.Y - within) continue;
            if(Vector3.DistanceSquared(a, b) <= .6f && SegmentTo(spot, a, b) <= within) return true;
        }
        return false;
    }

    /// <summary>(Placing's over) nothing more asked.</summary>
    internal void Drop() => overlay.StopLooking();
}
