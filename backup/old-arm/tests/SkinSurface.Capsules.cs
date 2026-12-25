// Cut from the plugin when APE's arm became the only one. Not built: see README.md.

// ---- Program.cs 959-1081 (at tag old-arm-last, less the branches to Pr96)
    private static (Vector3 A, Vector3 B, float R) Posed(BoneCapsule c) {
        var (at, turn) = BoneRest[c.Bone];
        return (at + Vector3.Transform(c.A, turn), at + Vector3.Transform(c.B, turn), c.Radius);
    }

    private static void Capsules() {
        var mesh = TorsoAndArm();
        var fittedFits = new List<CapsuleFit>();
        var fitted = BodyCapsules.Fit(mesh, new[] { "n_hara", "j_ude_a_r" }, b => BoneRest[b], b => ChildAt[b], null, fittedFits);
        Check(fitted.Length == 2 && fitted.Count(c => c.Bone == 0) == 1 && fitted.Count(c => c.Bone == 1) == 1, $"capsules: one each for torso and arm ({fitted.Length})");
        foreach(var (bone, name, a, b, r) in new[] {
                    (0, "torso", new Vector3(0, TorsoLow, 0), new Vector3(0, TorsoHigh, 0), TorsoR),
                    (1, "arm", new Vector3(ArmX, ArmLow, 0), new Vector3(ArmX, ArmHigh, 0), ArmR) }) {
            if(fitted.All(c => c.Bone != bone)) continue;
            var at = Array.FindIndex(fitted, c => c.Bone == bone);
            var (fa, fb, fr) = Posed(fitted[at]);
            var ends = MathF.Min(MathF.Max(Vector3.Distance(fa, a), Vector3.Distance(fb, b)), MathF.Max(Vector3.Distance(fa, b), Vector3.Distance(fb, a)));
            Check(MathF.Abs(fr - r) <= 0.1f * r && ends <= 0.02f && FitsSkin(fittedFits[at], 0.03f),
                $"capsule fit, {name}: radius {fr * 100:0.00} cm (made {r * 100:0.00}), ends {ends * 100:0.00} cm off the ones it was made from ({Fitted(fitted[at], fittedFits[at])})");
        }
        var posed = fitted.Select(Posed).ToArray();
        float Gap(Vector3 p) => BodyCapsules.Gap(p, posed);
        Check(Gap(new Vector3(0, 0, 0)) < -0.1f && Gap(new Vector3(ArmX, 0, 0)) < -0.03f && MathF.Abs(Gap(new Vector3(0, 0.1f, 0.2f)) - 0.07f) < 0.005f &&
              Gap(new Vector3(-0.5f, 0, 0)) > 0.3f && BodyCapsules.Gap(Vector3.Zero, ReadOnlySpan<(Vector3, Vector3, float)>.Empty) == float.MaxValue,
            $"Gap: inside below 0, outside above (torso's middle {Gap(Vector3.Zero) * 100:0.0}, arm's {Gap(new Vector3(ArmX, 0, 0)) * 100:0.0}, 7 cm in front {Gap(new Vector3(0, 0.1f, 0.2f)) * 100:0.0} cm)");

        // a pelvis wider than deep: two capsules side by side and a third between them, the surface close round them (with
        // the two alone, the front and back middle between their round ends was 2.7 cm out on this one, measured)
        var maker = new Maker();
        const float wide = 1.5f;
        maker.Revolve(TorsoRings(), Vector3.Zero, 48, 0, 0, wide: wide);
        var pelvis = maker.Build();
        var splitFits = new List<CapsuleFit>();
        var split = BodyCapsules.Fit(pelvis, new[] { "j_kosi" }, b => BoneRest[b], b => ChildAt[b], null, splitFits);
        var halves = split.Select(Posed).ToArray();
        var side = halves.Length == 3 && halves.Any(c => c.A.X < -0.01f && c.B.X < -0.01f) && halves.Any(c => c.A.X > 0.01f && c.B.X > 0.01f) && halves.Any(c => MathF.Abs(c.A.X) < 0.01f);
        var worst = 0f;
        for(var v = 0; v < pelvis.Rest.Length; v++)
            if(MathF.Abs(pelvis.Rest[v].Y) < TorsoHigh - 0.05f) worst = MathF.Max(worst, MathF.Abs(BodyCapsules.Gap(pelvis.Rest[v], halves)));
        var report = string.Join(", ", halves.Select((c, i) => $"x {(c.A.X + c.B.X) / 2 * 100:0.0} {Fitted(split[i], splitFits[i])}"));
        Check(side && worst < 0.03f && splitFits.All(f => FitsSkin(f, 0.03f)), $"capsule fit, pelvis 39 x 26 cm: three side by side ({report} cm), the skin within {worst * 100:0.0} cm of them");

        // an arm whose skin hangs off its helpers along its length (as the game's does: the shoulder cap off n_hkata, the
        // wrist's end off n_hte): counted for the arm, one capsule the arm's full length - on the arm bone alone it's short
        maker = new Maker();
        maker.Revolve(CapsuleRings(ArmLow, ArmHigh, ArmR, 4, 10), new Vector3(ArmX, 0, 0), 16, 1, 1, boneAt: y => y > 0.08f ? (ushort)2 : y < -0.03f ? (ushort)3 : (ushort)1);
        var limb = maker.Build();
        string[] limbNames = { "n_hara", "j_ude_a_r", "n_hkata_r", "n_hte_r" };
        (Vector3 At, Quaternion Turn)? LimbRest(int b) => b < BoneRest.Length ? BoneRest[b] : null;
        Vector3? LimbChild(int b) => b < ChildAt.Length ? ChildAt[b] : null;
        var foldedFits = new List<CapsuleFit>();
        var folded = BodyCapsules.Fit(limb, limbNames, LimbRest, LimbChild, new[] { 0, 1, 1, 1 }, foldedFits);
        var alone = BodyCapsules.Fit(limb, limbNames, LimbRest, LimbChild);
        var limbOk = folded.Length == 1 && folded[0].Bone == 1;
        var (la, lb, lr) = limbOk ? Posed(folded[0]) : default;
        var limbEnds = limbOk ? MathF.Min(MathF.Max(Vector3.Distance(la, new Vector3(ArmX, ArmLow, 0)), Vector3.Distance(lb, new Vector3(ArmX, ArmHigh, 0))),
            MathF.Max(Vector3.Distance(la, new Vector3(ArmX, ArmHigh, 0)), Vector3.Distance(lb, new Vector3(ArmX, ArmLow, 0)))) : float.MaxValue;
        var aloneArm = alone.Where(c => c.Bone == 1).Select(c => Vector3.Distance(c.A, c.B) + 2 * c.Radius).DefaultIfEmpty(0).Max();
        Check(limbOk && limbEnds <= 0.02f && MathF.Abs(lr - ArmR) <= 0.1f * ArmR && FitsSkin(foldedFits[0], 0.03f),
            $"capsule fit, an arm off its helpers: one capsule, radius {lr * 100:0.00} cm (made {ArmR * 100:0.00}), ends {limbEnds * 100:0.00} cm off " +
            $"({(limbOk ? Fitted(folded[0], foldedFits[0]) : "")}; {folded.Length} capsules; on the arm bone alone {aloneArm * 100:0.0} cm long in all, made {(ArmHigh - ArmLow + 2 * ArmR) * 100:0.0})");

        // a torso of real proportions (30 x 20 cm) up four spine bones 10 cm long, each turned as the game's are (along
        // their X): a bone shorter than four radii is pulled in by a quarter of its length - two capsules a bone, each with a
        // segment (not balls), the skin of each band close round them; the same with a groove down the spine
        const float spineR = 0.1f, spineWide = 1.5f, spineStep = 0.1f, spineLow = -0.2f;
        var spineTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        (Vector3 At, Quaternion Turn)? SpineRest(int b) => b < 4 ? (new Vector3(0, spineLow + spineStep * b, 0), spineTurn) : null;
        Vector3? SpineChild(int b) => b < 4 ? new Vector3(0, spineLow + spineStep * (b + 1), 0) : null;
        ushort SpineBone(float y) => (ushort)Math.Clamp((int)MathF.Floor((y - spineLow) / spineStep), 0, 3);
        (Vector3 A, Vector3 B, float R) SpinePosed(BoneCapsule c) {
            var (at, turn) = SpineRest(c.Bone)!.Value;
            return (at + Vector3.Transform(c.A, turn), at + Vector3.Transform(c.B, turn), c.Radius);
        }
        (SurfaceMesh Mesh, BoneCapsule[] Capsules, List<CapsuleFit> Fits) SpineFit(bool groove) {
            maker = new Maker();
            // (the groove: 2 cm deep down the middle of the back, some 2 cm wide)
            Func<float, float, float>? pressed = groove ? (u, _) => 0.02f * MathF.Exp(-MathF.Pow((u - MathF.PI) / 0.13f, 2)) : null;
            maker.Revolve(CapsuleRings(spineLow, spineLow + 4 * spineStep, spineR, 8, 32), Vector3.Zero, 64, 0, 0, wide: spineWide, pressed: pressed, boneAt: SpineBone);
            var built = maker.Build();
            var fits = new List<CapsuleFit>();
            return (built, BodyCapsules.Fit(built, new[] { "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c" }, SpineRest, SpineChild, null, fits), fits);
        }
        var (spine, spineFit, spineFits) = SpineFit(false);
        var (_, grooved, groovedFits) = SpineFit(true);
        var spinePosed = spineFit.Select(SpinePosed).ToArray();
        foreach(var bone in new[] { 1, 2 }) {
            var own = spineFit.Where(c => c.Bone == bone).Select(SpinePosed).ToArray();
            var shortest = own.Select(c => Vector3.Distance(c.A, c.B)).DefaultIfEmpty(0).Min();
            var pair = own.Length == 2 && own.Any(c => c.A.X < -0.01f) && own.Any(c => c.A.X > 0.01f);
            var bandWorst = 0f;
            for(var v = 0; v < spine.Rest.Length; v++)
                if(spine.FirstTri[v] >= 0 && SpineBone(spine.Rest[v].Y) == bone) bandWorst = MathF.Max(bandWorst, MathF.Abs(BodyCapsules.Gap(spine.Rest[v], spinePosed)));
            var bandReport = string.Join(", ", spineFit.Select((c, i) => (c, i)).Where(x => x.c.Bone == bone).Select(x => $"x {(SpinePosed(x.c).A.X + SpinePosed(x.c).B.X) / 2 * 100:0.0} {Fitted(x.c, spineFits[x.i])}"));
            var fitOk = spineFit.Select((c, i) => (c, i)).Where(x => x.c.Bone == bone).All(x => FitsSkin(spineFits[x.i], 0.03f));
            Check(pair && shortest >= 0.4f * spineStep && bandWorst < 0.03f && fitOk,
                $"capsule fit, spine bone {bone} of a torso 30 x 20 cm, 10 cm long: two side by side ({bandReport}), the skin within {bandWorst * 100:0.0} cm of them");
        }
        var spineMoved = Moved(spineFit, grooved, SpinePosed);
        Check(spineMoved <= 0.005f, $"capsule fit, the spine: the same with a groove down it ({spineMoved * 100:0.00} cm apart at most; with it: " +
            string.Join(", ", grooved.Select((c, i) => $"{c.Bone} {Fitted(c, groovedFits[i])}")) + ")");
    }

    // (a capsule's length x radius (and its fit: the 10th / 50th / 90th percentile of the outermost skin out past it), cm)
    private static string Fitted(BoneCapsule c, CapsuleFit f) =>
        $"{Vector3.Distance(c.A, c.B) * 100:0.0} x {c.Radius * 100:0.0} ({f.P10 * 100:0.0} / {f.P50 * 100:0.0} / {f.P90 * 100:0.0})";

    // (close round its skin: in most directions no more than 2 cm out of it, the skin no more than `most` out of it)
    private static bool FitsSkin(CapsuleFit f, float most) => f.P10 >= -0.02f && f.P90 <= most;

    // (how far two fits of the same capsules are apart: the furthest any end or radius moved, m - MaxValue, not as many)
    private static float Moved(BoneCapsule[] a, BoneCapsule[] b, Func<BoneCapsule, (Vector3 A, Vector3 B, float R)> posed) {
        if(a.Length != b.Length) return float.MaxValue;
        var most = 0f;
        for(var i = 0; i < a.Length; i++) {
            if(a[i].Bone != b[i].Bone) return float.MaxValue;
            var (aa, ab, ar) = posed(a[i]);
            var (ba, bb, br) = posed(b[i]);
            most = MathF.Max(most, MathF.Max(MathF.Max(Vector3.Distance(aa, ba), Vector3.Distance(ab, bb)), MathF.Abs(ar - br)));
        }
        return most;
    }


// ---- Program.cs 1082-1175 (at tag old-arm-last, less the branches to Pr96)
    // a pelvis as bodies have it, with the bones the game's skeleton has there: j_kosi at the waist's foot (its spine and
    // it start at one spot), the thighs' bones a hand lower and apart. Skin on j_kosi from the waist (1.05) down to the
    // top of the thighs (0.86), the hips wider than the waist, the belly in front; the butt bulging out behind and below
    // on its own bones (iv_shiri_l / _r, as bibo-style bodies have it); below that two thighs, on their own bones, a
    // centimetre apart at the crotch and further apart down to the knee. With inner parts: skin inside it on j_kosi (a
    // tube up the middle from the crotch, as a body mod models there) and a cleft between the butt's two bulges
    private static readonly (Vector3 At, Quaternion Turn)[] PelvisRest = {
        (new(0, 1.0f, 0), Quaternion.Normalize(new Quaternion(-0.5218f, 0.4772f, -0.5218f, 0.4772f))),   // j_kosi (turned as the game's)
        (new(0.085f, 0.9f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2)),          // j_asi_a_l
        (new(-0.085f, 0.9f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2)),         // j_asi_a_r
        (new(0.065f, 0.92f, -0.05f), Quaternion.Identity),                                              // iv_shiri_l
        (new(-0.065f, 0.92f, -0.05f), Quaternion.Identity),                                             // iv_shiri_r
    };
    private static readonly string[] PelvisNames = { "j_kosi", "j_asi_a_l", "j_asi_a_r", "iv_shiri_l", "iv_shiri_r" };
    private const float PelvisLow = 0.86f, PelvisHigh = 1.05f, KneeY = 0.545f;

    private static float Between(float y, params (float Y, float V)[] at) {
        if(y <= at[0].Y) return at[0].V;
        for(var k = 1; k < at.Length; k++)
            if(y <= at[k].Y) return at[k - 1].V + (at[k].V - at[k - 1].V) * (y - at[k - 1].Y) / (at[k].Y - at[k - 1].Y);
        return at[^1].V;
    }

    private static float Butt(float x, float y) {
        var sx = (MathF.Abs(x) - 0.07f) / 0.055f;
        var sy = (y - 0.89f) / 0.05f;
        return 0.055f * MathF.Exp(-sx * sx - sy * sy);
    }

    // (the cleft: 3 cm deep between the bulges, some 3 cm wide)
    private static float Cleft(float x, float y) => 0.03f * MathF.Exp(-MathF.Pow(x / 0.015f, 2) - MathF.Pow((y - 0.89f) / 0.05f, 2));

    private static SurfaceMesh PelvisBody(bool inner) {
        var maker = new Maker();
        const int pelvisRings = 39, cols = 96;
        Vector3 PelvisAt(int i, int j) {
            var u = 2 * MathF.PI * j / cols;
            // (behind, the butt's underside reaches down to its fold over the thighs, 0.83)
            var low = PelvisLow - 0.03f * MathF.Max(0, -MathF.Cos(u)) * MathF.Max(0, -MathF.Cos(u));
            var y = low + (PelvisHigh - low) * i / (pelvisRings - 1);
            var x = Between(y, (0.86f, 0.165f), (0.92f, 0.172f), (0.98f, 0.15f), (1.05f, 0.125f)) * MathF.Sin(u);
            var front = Between(y, (0.86f, 0.09f), (0.95f, 0.1f), (1.05f, 0.09f));
            var z = MathF.Cos(u) >= 0 ? front * MathF.Cos(u) : (0.085f + Butt(x, y) - (inner ? Cleft(x, y) : 0)) * MathF.Cos(u);
            return new Vector3(x, y, z);
        }
        maker.Tube(pelvisRings, cols, PelvisAt, 0, p => p.Z < 0 && Butt(p.X, p.Y) > 0.01f ? (ushort)(p.X >= 0 ? 3 : 4) : (ushort)0);
        // (the crotch: between the thighs' tops, from the belly's foot to the butt's, dipping to 0.83 in the middle - on j_kosi)
        const int crotchRows = 15, crotchCols = 9;
        Vector3 CrotchAt(int i, int j) {
            var z = -0.08f + 0.17f * i / (crotchRows - 1);
            var x = -0.035f + 0.07f * j / (crotchCols - 1);
            return new Vector3(x, 0.83f + 0.03f * (x / 0.035f) * (x / 0.035f) + 0.02f * (z / 0.085f) * (z / 0.085f), z);
        }
        maker.Tube(crotchRows, crotchCols, (i, j) => CrotchAt(i, j), 0, _ => 0);
        // (inside: a tube of 2 cm radius 10 cm up the middle from the crotch)
        if(inner) maker.Tube(11, 16, (i, j) => new Vector3(0.02f * MathF.Sin(2 * MathF.PI * j / 16), 0.83f + 0.01f * i, 0.02f * MathF.Cos(2 * MathF.PI * j / 16)), 0, _ => 0);
        foreach(var side in new[] { 1, -1 }) {
            const int thighRings = 21, thighCols = 48;
            Vector3 ThighAt(int i, int j) {
                var f = (float)i / (thighRings - 1);
                var y = KneeY + 0.01f + (PelvisLow - KneeY - 0.01f) * f;
                var r = 0.058f + (0.08f - 0.058f) * f;
                var u = 2 * MathF.PI * j / thighCols;
                return new Vector3(side * (0.09f - 0.005f * f) + MathF.Sin(u) * r, y, MathF.Cos(u) * r + 0.01f * (1 - f));
            }
            maker.Tube(thighRings, thighCols, ThighAt, 1, _ => side > 0 ? (ushort)1 : (ushort)2);
        }
        return SurfaceMesh.Build(maker.Source, b => b < PelvisRest.Length ? PelvisRest[b] : null);
    }

    private static (Vector3 A, Vector3 B, float R) PelvisPosed(BoneCapsule c) {
        var (at, turn) = PelvisRest[c.Bone];
        return (at + Vector3.Transform(c.A, turn), at + Vector3.Transform(c.B, turn), c.Radius);
    }

    private static void PelvisFit() {
        Vector3? Child(int b) => b == 0 ? (PelvisRest[1].At + PelvisRest[2].At) / 2 : b is 1 or 2 ? new Vector3(PelvisRest[b].At.X * 1.06f, KneeY, 0.01f) : null;
        (Vector3 At, Quaternion Turn)? Rest(int b) => b < PelvisRest.Length ? PelvisRest[b] : null;
        // (the butt counted for the pelvis, as the game's glue does: SkinSurfaceGame.cs CapsuleBoneFor)
        (BoneCapsule[] Capsules, List<CapsuleFit> Fits) FitBody(bool inner) {
            var fits = new List<CapsuleFit>();
            return (BodyCapsules.Fit(PelvisBody(inner), PelvisNames, Rest, Child, new[] { 0, 1, 2, 0, 0 }, fits), fits);
        }
        string Report((BoneCapsule[] Capsules, List<CapsuleFit> Fits) fit) =>
            string.Join("; ", fit.Capsules.Select((c, i) => $"{PelvisNames[c.Bone]} x {(PelvisPosed(c).A.X + PelvisPosed(c).B.X) / 2 * 100:0.0} {Fitted(c, fit.Fits[i])}"));
        var plain = FitBody(false);
        var full = FitBody(true);
        // (the pelvis's and the thighs' tops: the skin up to 4 cm out of them in a tenth of the directions)
        Check(full.Capsules.Count(c => c.Bone == 0) == 3 && full.Fits.All(f => FitsSkin(f, 0.04f)),
            $"capsule fit, a pelvis with hips, butt and thighs (length x radius (p10 / p50 / p90 of the skin out of it), cm): {Report(full)}");
        var moved = Moved(plain.Capsules, full.Capsules, PelvisPosed);
        Check(moved <= 0.005f, $"capsule fit, the pelvis: the same with skin inside it and the butt's cleft as without ({moved * 100:0.00} cm apart at most; without: {Report(plain)})");
    }

