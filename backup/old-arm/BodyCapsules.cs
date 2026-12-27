// Cut from the plugin when APE's arm became the only one. Not built: see README.md.

// ---- SkinSurface.cs 1022-1229 (at tag old-arm-last, less the branches to Pr96)

/// <summary>A capsule round the skin following a bone: its ends in the bone's own rest space, its radius (model units).</summary>
internal readonly record struct BoneCapsule(int Bone, Vector3 A, Vector3 B, float Radius);

/// <summary>How well a capsule fits its skin (BodyCapsules.Fit): over the directions round its line that count, the 10th, 50th
/// and 90th percentile of how far the outermost skin is out past the capsule's surface (m; below 0 the capsule stands out of
/// the skin there).</summary>
internal readonly record struct CapsuleFit(float P10, float P50, float P90);

/// <summary>Capsules fitted to a body's surface, one a bone (two side by side for the spine and three for the pelvis, which
/// are wider than deep), for the arms' model to keep out of.</summary>
internal static class BodyCapsules {
    public const int Fewest = 40;   // (a bone with fewer vertices of its own gets none - a half of a split one, half that)
    private static readonly string[] SideBySide = { "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c" };
    private const float MergeWithin = 0.03f;   // (m: two halves whose lines are closer than this are one capsule)
    private const int Round = 16;              // (the envelope's bins round a capsule's line)
    private const float Slice = 0.025f;        // (m: and along it)
    // (a capsule's radius: this percentile of its envelope - inside the skin in most directions, the skin a few cm out of it
    // in the rest; at the 40th the pelvis's middle one stood 2.2 cm out of the crotch in a tenth of them, on a test body)
    private const float RadiusAt = 0.35f;

    /// <summary>
    /// The capsules of a surface. Per bone: the vertices that follow it most (its own skin, if it has any; else all);
    /// the axis the way to its child at rest (<paramref name="childAt"/>: the child's rest position, model space; null:
    /// the way the vertices spread most); the segment from the 5th to the 95th percentile along it, pulled in by the radius
    /// at each end (a bone shorter than four radii by a quarter of its length: see FitOne). The axis runs through the
    /// middle of the vertices' spread across it (5th to 95th percentile) - for a half of the pelvis or the spine, the
    /// depth's half in from its outer side, so the two round ends fill a body wider than deep (the pelvis a third between
    /// them; two whose lines are within MergeWithin one). The radius is fitted to the outer skin only (see FitOne).
    /// <paramref name="countsFor"/>: per bone, the bone its vertices count for (a limb's helper bones: its limb's; null, or
    /// a bone past its end: each its own). <paramref name="fits"/>: how well each capsule fits its skin, in the same order.
    /// </summary>
    public static BoneCapsule[] Fit(SurfaceMesh mesh, IReadOnlyList<string> boneNames, Func<int, (Vector3 At, Quaternion Turn)?> boneRest,
        Func<int, Vector3?> childAt, IReadOnlyList<int>? countsFor = null, List<CapsuleFit>? fits = null) {
        var bones = mesh.BonePatches.Length;
        if(countsFor != null) foreach(var to in countsFor) bones = Math.Max(bones, to + 1);
        var all = new List<int>?[bones];
        var own = new List<int>?[bones];
        for(var v = 0; v < mesh.Rest.Length; v++) {
            if(mesh.Weld[v] != v || mesh.FirstTri[v] < 0) continue;   // (each spot of the surface once)
            var bone = mesh.MainBone(v);
            if(countsFor != null && bone >= 0 && bone < countsFor.Count && countsFor[bone] >= 0) bone = countsFor[bone];
            if(bone < 0 || bone >= bones) continue;
            (all[bone] ??= new List<int>()).Add(v);
            if(mesh.OwnSkin[v]) (own[bone] ??= new List<int>()).Add(v);
        }
        var made = new List<(BoneCapsule Capsule, CapsuleFit Fit)>();
        var points = new List<Vector3>();
        for(var bone = 0; bone < bones; bone++) {
            var list = own[bone] is { Count: > 0 } ? own[bone]! : all[bone];
            if(list == null || list.Count < Fewest || boneRest(bone) is not { } rest) continue;
            var undo = Quaternion.Inverse(Quaternion.Normalize(rest.Turn));
            points.Clear();
            foreach(var v in list) points.Add(mesh.Rest[v]);
            var axis = childAt(bone) is { } child && Vector3.Distance(child, rest.At) > 0.001f ? Vector3.Normalize(child - rest.At) : Spread(points);
            // (across: the body's left and right, square to the axis)
            var across = Vector3.UnitX - axis * Vector3.Dot(Vector3.UnitX, axis);
            if(across.LengthSquared() < 0.01f) across = Vector3.UnitZ - axis * Vector3.Dot(Vector3.UnitZ, axis);
            across = Vector3.Normalize(across);
            var name = bone < boneNames.Count ? boneNames[bone] : "";
            if(Array.IndexOf(SideBySide, name) >= 0) {
                for(var side = -1; side <= 1; side += 2) {
                    var half = new List<Vector3>();
                    foreach(var p in points) if(Vector3.Dot(p - rest.At, across) >= 0 == side > 0) half.Add(p);
                    if(half.Count >= Fewest / 2) made.Add(FitOne(bone, half, rest.At, undo, axis, across, side));
                }
                if(made.Count < 2 || made[^1].Capsule.Bone != bone || made[^2].Capsule.Bone != bone) continue;
                var turn = Quaternion.Normalize(rest.Turn);
                float Line(BoneCapsule c) => Vector3.Dot(Vector3.Transform(c.A, turn), across);
                float left = Line(made[^2].Capsule), right = Line(made[^1].Capsule);
                // (two whose lines are this near are one: one round both stands hardly further out of the skin - and each
                // the arm's model tests costs, measured 2026-12-20)
                if(right - left < MergeWithin) {
                    made.RemoveRange(made.Count - 2, 2);
                    made.Add(FitOne(bone, points, rest.At, undo, axis, across, 0));
                    continue;
                }
                // (the pelvis a third between them, on the skin between their lines, fitted to the front and back only:
                // the belly and the butt are out past the two round ends in the middle - with two, a fifth of the pelvis's
                // skin was 3 to 6 cm out of them, measured 2026-12-20 on a test body)
                if(name == "j_kosi") {
                    var middle = new List<Vector3>();
                    foreach(var p in points) {
                        var a = Vector3.Dot(p - rest.At, across);
                        if(a > left && a < right) middle.Add(p);
                    }
                    if(middle.Count >= Fewest / 2) made.Add(FitOne(bone, middle, rest.At, undo, axis, across, 0, frontAndBack: true));
                }
            } else made.Add(FitOne(bone, points, rest.At, undo, axis, across, 0));
        }
        var capsules = new BoneCapsule[made.Count];
        for(var i = 0; i < made.Count; i++) {
            capsules[i] = made[i].Capsule;
            fits?.Add(made[i].Fit);
        }
        return capsules;
    }

    /// <summary>
    /// One capsule round <paramref name="points"/>. The radius is fitted to the outer skin: the envelope round its line -
    /// in bins round it (Round) and along it (Slice), each the furthest of its vertices from the segment - and the radius
    /// RadiusAt of the bins that count: a half's, not those facing the midline (the other half is there, and the cut down
    /// the middle); <paramref name="frontAndBack"/> (the pelvis's middle one), only those facing front and back. Skin
    /// inside the body is never the furthest out in any direction, so it's left out: fitted to all the vertices, a
    /// body's crotch, what a body mod models inside it, the butt's cleft and the spine's groove counted as skin (kept
    /// inside them, the pelvis's capsules came out balls of 3.7 cm, the skin up to 15 cm out of them: measured in game
    /// 2026-12-20). <paramref name="side"/>: a half's (-1 / +1, the line its depth's half in from its outer side) or 0.
    /// </summary>
    private static (BoneCapsule, CapsuleFit) FitOne(int bone, List<Vector3> points, Vector3 at, Quaternion undo, Vector3 axis, Vector3 across, int side,
        bool frontAndBack = false) {
        var deep = Vector3.Cross(axis, across);
        var n = points.Count;
        float[] along = new float[n], side1 = new float[n], side2 = new float[n];
        for(var i = 0; i < n; i++) {
            var d = points[i] - at;
            along[i] = Vector3.Dot(d, axis);
            side1[i] = Vector3.Dot(d, across);
            side2[i] = Vector3.Dot(d, deep);
        }
        float acrossLow = Percentile(side1, 0.05f), acrossHigh = Percentile(side1, 0.95f);
        float deepLow = Percentile(side2, 0.05f), deepHigh = Percentile(side2, 0.95f);
        var deepMid = (deepLow + deepHigh) / 2;
        var depth = (deepHigh - deepLow) / 2;
        var acrossMid = side > 0 ? MathF.Max(acrossHigh - depth, 0) : side < 0 ? MathF.Min(acrossLow + depth, 0) : (acrossLow + acrossHigh) / 2;
        bool Counts(int k) {
            var way = (k + 0.5f) * 2 * MathF.PI / Round;
            return frontAndBack ? MathF.Abs(MathF.Sin(way)) > 0.7f : side * MathF.Cos(way) >= -0.5f;
        }
        float low = Percentile(along, 0.05f), high = Percentile(along, 0.95f);
        var radius = Percentile(Envelope(along, side1, side2, acrossMid, deepMid, low, high, Counts), RadiusAt);
        // (pulled in by the radius, the round ends end where the skin does - but a bone shorter than four radii (the
        // spine's, the neck's, the pelvis's: wider than long) only by a quarter of its length, so half of it stays a
        // segment and its round ends reach into the next bone's: pulled in by the radius each was a ball (measured
        // 2026-12-20), and between two balls up the spine the skin is a few centimetres out of both)
        var pull = MathF.Min(radius, MathF.Max(high - low, 0) / 4);
        low += pull;
        high -= pull;
        if(low > high) low = high = (low + high) / 2;
        // (and again round the segment it ends up with: past its ends the skin is measured from them)
        var envelope = Envelope(along, side1, side2, acrossMid, deepMid, low, high, Counts);
        radius = Percentile(envelope, RadiusAt);
        for(var i = 0; i < envelope.Length; i++) envelope[i] -= radius;
        var fit = new CapsuleFit(Percentile(envelope, 0.1f), Percentile(envelope, 0.5f), Percentile(envelope, 0.9f));
        var line = at + across * acrossMid + deep * deepMid;
        return (new BoneCapsule(bone, Vector3.Transform(line + axis * low - at, undo), Vector3.Transform(line + axis * high - at, undo), radius), fit);
    }

    // the outer skin round a line (at acrossMid, deepMid across it) from low to high along it: per bin round it and slice
    // along it, the furthest of the vertices in it from that segment - the bins that count, any with vertices in them
    // (none counting: all of them)
    private static float[] Envelope(float[] along, float[] side1, float[] side2, float acrossMid, float deepMid, float low, float high, Func<int, bool> counts) {
        var first = float.MaxValue;
        foreach(var a in along) first = MathF.Min(first, a);
        var bins = new Dictionary<int, float>();
        for(var i = 0; i < along.Length; i++) {
            float x = side1[i] - acrossMid, y = side2[i] - deepMid;
            var way = MathF.Atan2(y, x);
            if(way < 0) way += 2 * MathF.PI;
            var k = Math.Min((int)(way / (2 * MathF.PI) * Round), Round - 1);
            var past = along[i] - Math.Clamp(along[i], low, high);
            var far = MathF.Sqrt(past * past + x * x + y * y);
            var key = (int)((along[i] - first) / Slice) * Round + k;
            bins[key] = bins.TryGetValue(key, out var was) ? MathF.Max(was, far) : far;
        }
        var counted = new List<float>();
        foreach(var (key, far) in bins) if(counts(key % Round)) counted.Add(far);
        if(counted.Count == 0) counted.AddRange(bins.Values);
        return counted.ToArray();
    }

    private static float Percentile(float[] values, float q) {
        var sorted = (float[])values.Clone();
        Array.Sort(sorted);
        return sorted[Math.Clamp((int)MathF.Round(q * (sorted.Length - 1)), 0, sorted.Length - 1)];
    }

    // the way a set of points spreads most (the covariance's largest axis, by power iteration)
    private static Vector3 Spread(List<Vector3> points) {
        var mean = Vector3.Zero;
        foreach(var p in points) mean += p;
        mean /= points.Count;
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach(var p in points) {
            var d = p - mean;
            xx += d.X * d.X; xy += d.X * d.Y; xz += d.X * d.Z; yy += d.Y * d.Y; yz += d.Y * d.Z; zz += d.Z * d.Z;
        }
        var way = xx >= yy && xx >= zz ? Vector3.UnitX : yy >= zz ? Vector3.UnitY : Vector3.UnitZ;
        for(var k = 0; k < 32; k++) {
            var next = new Vector3(xx * way.X + xy * way.Y + xz * way.Z, xy * way.X + yy * way.Y + yz * way.Z, xz * way.X + yz * way.Y + zz * way.Z);
            if(next.LengthSquared() < 1e-30f) break;
            way = Vector3.Normalize(next);
        }
        return way;
    }

    /// <summary>How far <paramref name="p"/> is outside the nearest of the capsules (posed: in one space with it): above 0
    /// outside, below inside. float.MaxValue with none.</summary>
    public static float Gap(Vector3 p, ReadOnlySpan<(Vector3 A, Vector3 B, float R)> posed) {
        var gap = float.MaxValue;
        foreach(var c in posed) {
            var ab = c.B - c.A;
            var l = ab.LengthSquared();
            var t = l < 1e-12f ? 0 : Math.Clamp(Vector3.Dot(p - c.A, ab) / l, 0, 1);
            gap = MathF.Min(gap, Vector3.Distance(p, c.A + ab * t) - c.R);
        }
        return gap;
    }
}
