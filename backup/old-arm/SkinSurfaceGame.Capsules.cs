// Cut from the plugin when APE's arm became the only one. Not built: see README.md.

// ---- SkinPoints.cs 137-138 (at tag old-arm-last, less the branches to Pr96)
        public BoneCapsule[] Capsules = Array.Empty<BoneCapsule>();
        public CapsuleFit[] CapsuleFits = Array.Empty<CapsuleFit>();   // (how well each of those fits its skin: dev readout only)

// ---- SkinSurfaceGame.cs 36-73 (at tag old-arm-last, less the branches to Pr96)
    // the body's bones whose capsules the arms keep out of (not hair, breasts, fingers, the tail)
    private static readonly HashSet<string> CapsuleBones = new(StringComparer.Ordinal) {
        "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao", "j_asi_a_l", "j_asi_a_r", "j_asi_b_l", "j_asi_b_r",
        "j_asi_c_l", "j_asi_c_r", "j_ude_a_l", "j_ude_a_r", "j_ude_b_l", "j_ude_b_r",
    };

    // (the child a capsule's axis points to where a bone has several - the middle of them if more than one is named: the
    // spine up to the head, the head itself none; the pelvis down to between the thighs (the spine starts where it is); the
    // arms and legs down their chain, not to their helpers. Any other bone its only child, if it has one)
    private static readonly Dictionary<string, string[]> CapsuleChild = new(StringComparer.Ordinal) {
        ["j_kosi"] = new[] { "j_asi_a_l", "j_asi_a_r" }, ["j_sebo_a"] = new[] { "j_sebo_b" }, ["j_sebo_b"] = new[] { "j_sebo_c" },
        ["j_sebo_c"] = new[] { "j_kubi" }, ["j_kubi"] = new[] { "j_kao" }, ["j_kao"] = Array.Empty<string>(),
        ["j_ude_a_l"] = new[] { "j_ude_b_l" }, ["j_ude_a_r"] = new[] { "j_ude_b_r" }, ["j_ude_b_l"] = new[] { "j_te_l" }, ["j_ude_b_r"] = new[] { "j_te_r" },
        ["j_asi_a_l"] = new[] { "j_asi_b_l" }, ["j_asi_a_r"] = new[] { "j_asi_b_r" }, ["j_asi_b_l"] = new[] { "j_asi_c_l" }, ["j_asi_b_r"] = new[] { "j_asi_c_r" },
        ["j_asi_c_l"] = new[] { "j_asi_d_l" }, ["j_asi_c_r"] = new[] { "j_asi_d_r" },
    };

    /// <summary>The capsule bone a bone's skin counts for: itself; a limb's helper (n_hkata, n_hhiji, n_hte, n_hizasoubi...,
    /// and the iv_ bones of an arm or leg) its nearest capsule bone up through helpers only; null: none. Fitted on the limb
    /// bone alone, a limb whose skin hangs off its helpers came out far too short (the forearm 2.8 cm, measured 2026-12-20).
    /// The butt's (iv_shiri_l / _r) count for the pelvis: left out, the butt was 4 to 6 cm out of the pelvis's capsules on a
    /// test body (2026-12-20), counted the pelvis's still stay inside its skin. The body's other iv_ bones (a penis's) are
    /// left out: they'd stretch the pelvis.</summary>
    private static string? CapsuleBoneFor(string bone, Dictionary<string, string> parents) {
        if(CapsuleBones.Contains(bone)) return bone;
        static bool Helper(string name) => name.StartsWith("n_h", StringComparison.Ordinal) || name.StartsWith("iv_", StringComparison.Ordinal);
        if(!Helper(bone)) return null;
        var at = bone;
        for(var guard = 0; guard < 16 && parents.TryGetValue(at, out var up); guard++) {
            if(CapsuleBones.Contains(up))
                return bone.StartsWith("n_h", StringComparison.Ordinal) || up.StartsWith("j_ude_", StringComparison.Ordinal) || up.StartsWith("j_asi_", StringComparison.Ordinal)
                    || up == "j_kosi" && bone.StartsWith("iv_shiri", StringComparison.Ordinal) ? up : null;
            if(!Helper(up)) return null;
            at = up;
        }
        return null;
    }


// ---- SkinSurfaceGame.cs 264-294 (at tag old-arm-last, less the branches to Pr96)
            // the capsules: the body's bones only
            var children = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach(var (child, parent) in cloud.Parents) {
                if(!children.TryGetValue(parent, out var list)) children[parent] = list = new List<string>();
                list.Add(child);
            }
            Vector3? ChildAt(int bone) {
                var name = cloud.BoneNames[bone];
                var named = CapsuleChild.TryGetValue(name, out var listed) ? listed : children.TryGetValue(name, out var list) && list.Count == 1 ? new[] { list[0] } : null;
                if(named == null || named.Length == 0) return null;
                var sum = Vector3.Zero;
                foreach(var child in named) {
                    if(!cloud.Rest.TryGetValue(child, out var rest)) return null;
                    sum += rest.At;
                }
                return sum / named.Length;
            }
            // (a limb's helper bones count for the limb)
            var countsFor = new int[cloud.BoneNames.Count];
            for(var b = 0; b < countsFor.Length; b++)
                countsFor[b] = CapsuleBoneFor(cloud.BoneNames[b], cloud.Parents) is { } to && slotOf.TryGetValue(to, out var toSlot) ? toSlot : b;
            var fitAll = new List<CapsuleFit>();
            var capsuleList = new List<BoneCapsule>();
            var fitList = new List<CapsuleFit>();
            var fitted = BodyCapsules.Fit(mesh, cloud.BoneNames, RestOf, ChildAt, countsFor, fitAll);
            for(var c = 0; c < fitted.Length; c++)
                if(fitted[c].Bone < cloud.BoneNames.Count && CapsuleBones.Contains(cloud.BoneNames[fitted[c].Bone])) {
                    capsuleList.Add(fitted[c]);
                    fitList.Add(fitAll[c]);
                }
            var capsules = capsuleList.ToArray();

// ---- SkinSurfaceGame.cs 363-366 (at tag old-arm-last, less the branches to Pr96)
            // (each capsule's bone, length and radius: what the arms keep out of - DebugCapsules has them posed)
            if(capsules.Length > 0)
                lines.Add("  capsules (bone length x radius, cm): " + string.Join(", ", Array.ConvertAll(capsules,
                    c => FormattableString.Invariant($"{cloud.BoneNames[c.Bone]} {Vector3.Distance(c.A, c.B) * 100:0.0}x{c.Radius * 100:0.0}"))));

// ---- SkinSurfaceGame.cs 370-373 (at tag old-arm-last, less the branches to Pr96)
            // (published: the points' Surf, the capsules, the surface last - read only while it's there)
            for(var n = 0; n < surf.Length; n++) cloud.Vertices[n].Surf = surf[n];
            cloud.Capsules = capsules;
            cloud.CapsuleFits = fitList.ToArray();

// ---- SkinSurfaceGame.cs 391-449 (at tag old-arm-last, less the branches to Pr96)
    // ---------------------------------------------------------------- the capsules round the body (bone update)

    /// <summary>A capsule of a skin (cloud.Capsules) where it is now, in its character's model space: its ends through its
    /// bone as it is this frame (SkinBoneNow - as the skin following that bone moves), its radius grown as the bone is.
    /// False: the bone not found.</summary>
    private unsafe bool CapsuleNow(Body body, hkaPose* pose, SkinCloud cloud, BoneCapsule c, out Vector3 a, out Vector3 b, out float r) {
        a = b = default;
        r = 0;
        if((uint)c.Bone >= (uint)cloud.BoneNames.Count || !cloud.Rest.TryGetValue(cloud.BoneNames[c.Bone], out var rest) ||
           !SkinBoneNow(body, pose, cloud, c.Bone, out var m)) return false;
        // (its ends are in the bone's own rest space, turned but not grown: back into the rest pose, then on as the skin goes)
        var turn = Quaternion.Normalize(rest.Turn);
        a = Vector3.Transform(rest.At + Vector3.Transform(c.A, turn), m);
        b = Vector3.Transform(rest.At + Vector3.Transform(c.B, turn), m);
        r = c.Radius * (new Vector3(m.M11, m.M12, m.M13).Length() + new Vector3(m.M21, m.M22, m.M23).Length() + new Vector3(m.M31, m.M32, m.M33).Length()) / 3;
        return float.IsFinite(a.X + a.Y + a.Z + b.X + b.Y + b.Z + r);
    }

    /// <summary>
    /// Dev only (for the game checks; goes in S9): a character's capsules - each one's bone, its length and radius at rest
    /// (cm), and where it is now in the world (its two ends, its radius, m), as the arms' model poses them; NaN ends: its bone
    /// not found. Empty: no surface (or none fitted) - the arms keep out of the torso's one capsule then.
    /// </summary>
    internal unsafe List<(string Bone, float Length, float Radius, Vector3 A, Vector3 B, float R)> DebugCapsules(nint actor) {
        var list = new List<(string, float, float, Vector3, Vector3, float)>();
        if(!skins.TryGetValue(actor, out var cloud) || cloud.Surface == null) return list;
        var pose = Pose(actor, out _);
        var rooted = Root(actor, out var at, out var turn, out var scale);
        foreach(var c in cloud.Capsules) {
            Vector3 a = new(float.NaN), b = new(float.NaN);
            var r = float.NaN;
            if(pose != null && rooted && CapsuleNow(BodyFor(actor), pose, cloud, c, out var ma, out var mb, out var mr)) {
                a = at + Vector3.Transform(ma * scale, turn);
                b = at + Vector3.Transform(mb * scale, turn);
                r = mr * (scale.X + scale.Y + scale.Z) / 3;
            }
            list.Add((c.Bone < cloud.BoneNames.Count ? cloud.BoneNames[c.Bone] : $"#{c.Bone}", Vector3.Distance(c.A, c.B) * 100, c.Radius * 100, a, b, r));
        }
        return list;
    }

    /// <summary>
    /// Dev only (for the game checks; goes in S9): how well a character's capsules fit its skin - each one's bone, length and
    /// radius at rest, and the 10th / 50th / 90th percentile of how far its outer skin is out past it (cm; below 0 the capsule
    /// stands out of the skin: BodyCapsules.Fit). Empty: no surface (or none fitted).
    /// </summary>
    internal List<(string Bone, float Length, float Radius, float P10, float P50, float P90)> DebugCapsuleFit(nint actor) {
        var list = new List<(string, float, float, float, float, float)>();
        if(!skins.TryGetValue(actor, out var cloud) || cloud.Surface == null) return list;
        // (read once each: a build may replace them meanwhile)
        var capsules = cloud.Capsules;
        var fits = cloud.CapsuleFits;
        for(var i = 0; i < Math.Min(capsules.Length, fits.Length); i++) {
            var (c, f) = (capsules[i], fits[i]);
            list.Add((c.Bone < cloud.BoneNames.Count ? cloud.BoneNames[c.Bone] : $"#{c.Bone}", Vector3.Distance(c.A, c.B) * 100, c.Radius * 100, f.P10 * 100, f.P50 * 100, f.P90 * 100));
        }
        return list;
    }

