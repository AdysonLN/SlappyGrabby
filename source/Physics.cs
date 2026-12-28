using System;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

/// <summary>Body part and skin surface categories for grabs, slaps, springs, and hand holds.</summary>
public enum ZoneKind { Butt, Breasts, Belly, Thighs, Penis, Balls, Body, Skin, Hand, Ears, Tail, Hair }
// Body: the torso's skin (for the arm not to go through it; touchable too). Skin: the rest of the body's skin (arms, legs,
// neck...) - a hand can rest anywhere on it, it just doesn't pull anything.

/// <summary>
/// One grabbable part: which bone moves, where its circle sits and how it springs.
/// Numbers follow the Physics Bones Guide (butt slides + tilts, breasts swing, belly bulges, thighs spin).
/// </summary>
public sealed record ZoneDef(
    string Name, ZoneKind Kind, string Bone,
    float Radius,          // circle radius, metres on a normal-sized character
    float Frequency,       // bounce speed, Hz
    float Damping,         // 0 = bounces forever, 1 = no bounce
    float MaxPull,         // how far a grab can drag the bone, metres
    float MaxAngle,        // how far it can tilt / spin, degrees
    float MoveShare,       // how much of a grab moves the bone (location)
    float TiltShare,       // how much of a grab tilts it (rotation)
    float SlapKick,        // slap push, m/s
    float SlapSpin,        // slap spin, degrees
    float SlapBulge,       // slap squash / bulge (scale)
    float Squeeze,         // squash while held (scale)
    string[] Carry,        // child bones that go along with it (so whatever the body is weighted to moves)
    bool Twist = false,    // true: turns round itself (thigh, spine); false: slides and tilts (soft bones)
    string[][]? Chains = null,   // bone chains, base to tip, that bend along their length like a snake (the penis)
    float PullLimit = 1f,        // this part's own share of the pull limit (how far a grab can take it)
    float FingerAngle = 0f) {    // grabbing with a hand: where the fingers point, degrees round the part from its "up"
                                 // (0 = up the body, 90 = toward the body's middle, 180 = down)

    /// <summary>The soft bones in a thigh: the back one (iv_daitai_phys, with the copies clothing uses) and the front
    /// one (ya_daitai_phys). Whichever the body is weighted to moves.</summary>
    private static string[] ThighFlesh(string side) => new[] {
        $"iv_daitai_phys_{side}", $"nf_iv_daitai_phys_{side}", $"nf_pnty_nf_iv_daitai_phys_{side}", $"nf_pant_nf_iv_daitai_phys_{side}",
        $"ya_daitai_phys_{side}" };

    public static readonly ZoneDef[] All = {
        new("Left cheek", ZoneKind.Butt, "iv_shiri_l", 0.10f, 2.4f, 0.22f, 0.10f, 14f, 1.0f, 0.55f, 1.5f, 10f, 0.07f, 0.04f, new[] { "ya_shiri_phys_l" }, FingerAngle: 180f),
        new("Right cheek", ZoneKind.Butt, "iv_shiri_r", 0.10f, 2.4f, 0.22f, 0.10f, 14f, 1.0f, 0.55f, 1.5f, 10f, 0.07f, 0.04f, new[] { "ya_shiri_phys_r" }, FingerAngle: 180f),
        new("Left breast", ZoneKind.Breasts, "j_mune_l", 0.085f, 1.9f, 0.2f, 0.07f, 30f, 0.45f, 1.0f, 1.1f, 8f, 0.05f, 0.03f, new[] { "iv_c_mune_l", "iv_kyokin_phys_l" }, PullLimit: 0.5f, FingerAngle: 0f),
        new("Right breast", ZoneKind.Breasts, "j_mune_r", 0.085f, 1.9f, 0.2f, 0.07f, 30f, 0.45f, 1.0f, 1.1f, 8f, 0.05f, 0.03f, new[] { "iv_c_mune_r", "iv_kyokin_phys_r" }, PullLimit: 0.5f, FingerAngle: 0f),
        // belly: a small twist round the spine, a touch of scale, almost no sliding
        new("Belly", ZoneKind.Belly, "j_sebo_a", 0.12f, 2.6f, 0.3f, 0.006f, 5f, 0.08f, 1.0f, 0.1f, 3f, 0.025f, 0.01f,
            new[] { "iv_fukubu_phys", "iv_fukubu_phys_l", "iv_fukubu_phys_r" }, true, FingerAngle: 90f),
        // thighs: mostly a twist round the thigh itself, a little scale jiggle, barely any sliding
        new("Left thigh", ZoneKind.Thighs, "j_asi_a_l", 0.09f, 3.5f, 0.25f, 0.012f, 18f, 0.12f, 1.0f, 0.2f, 14f, 0.05f, 0.02f, ThighFlesh("l"), true, PullLimit: 0.3f, FingerAngle: 180f),
        new("Right thigh", ZoneKind.Thighs, "j_asi_a_r", 0.09f, 3.5f, 0.25f, 0.012f, 18f, 0.12f, 1.0f, 0.2f, 14f, 0.05f, 0.02f, ThighFlesh("r"), true, PullLimit: 0.3f, FingerAngle: 180f),
        // penis: the erect chain and the flaccid one bend together (only one of them shows at a time); no sliding,
        // a grab or slap swings the whole length and the tip follows behind the base
        new("Penis", ZoneKind.Penis, "iv_ochinko_a", 0.05f, 2.6f, 0.22f, 0f, 75f, 0f, 0.8f, 0f, 30f, 0f, 0f, Array.Empty<string>(),
            Chains: new[] {
                new[] { "iv_ochinko_a", "iv_ochinko_b", "iv_ochinko_c", "iv_ochinko_d", "iv_ochinko_e", "iv_ochinko_f" },
                new[] { "iv_funyachin_phy_a", "iv_funyachin_phy_b", "iv_funyachin_phy_c", "iv_funyachin_phy_d" } }, FingerAngle: 90f),
        // balls: left and right each slide, swing and squish (with the copies clothing uses)
        new("Left ball", ZoneKind.Balls, "iv_kintama_phys_l", 0.045f, 1.43f, 0.18f, 0.04f, 12f, 1.0f, 0.4f, 1.2f, 8f, 0.06f, 0.05f,
            new[] { "iv_kougan_l", "nf_iv_kintama_phys_l", "nf_pnty_nf_iv_kintama_phys_l", "nf_pant_nf_iv_kintama_phys_l" }, PullLimit: 0.4f, FingerAngle: 0f),
        new("Right ball", ZoneKind.Balls, "iv_kintama_phys_r", 0.045f, 1.43f, 0.18f, 0.04f, 12f, 1.0f, 0.4f, 1.2f, 8f, 0.06f, 0.05f,
            new[] { "iv_kougan_r", "nf_iv_kintama_phys_r", "nf_pnty_nf_iv_kintama_phys_r", "nf_pant_nf_iv_kintama_phys_r" }, PullLimit: 0.4f, FingerAngle: 0f),
        // anywhere else on the body: a hand rests on it (where you click), nothing is pulled. Last, so the others keep
        // their numbers (sync sends them)
        new("Skin", ZoneKind.Skin, "j_kosi", 0.05f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, Array.Empty<string>(), FingerAngle: 180f),
        // someone's hand: hand holding (both hands meet - their arm moves too)
        new("Hand L", ZoneKind.Hand, "j_te_l", 0.05f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, Array.Empty<string>(), FingerAngle: 0f),
        new("Hand R", ZoneKind.Hand, "j_te_r", 0.05f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, Array.Empty<string>(), FingerAngle: 0f),
        // ears and the tail: pulled, they turn (bend along their bones, the tip trailing) and spring back. (This spring is
        // just the pull - calm; the links' own swing on top of it is in LooseChains.) Every race's
        // ear bones are listed - a skeleton only has some (j_mimi: most; j_zera..j_zerd: Viera's long ears)
        new("Left ear", ZoneKind.Ears, "j_mimi_l", 0.035f, 3.0f, 0.35f, 0f, 90f, 0f, 1.0f, 0f, 25f, 0f, 0f, Array.Empty<string>(),
            Chains: new[] { new[] { "j_zera_a_l", "j_zera_b_l" }, new[] { "j_zerb_a_l", "j_zerb_b_l" }, new[] { "j_zerc_a_l", "j_zerc_b_l" },
                new[] { "j_zerd_a_l", "j_zerd_b_l" }, new[] { "j_mimi_l" } }),
        new("Right ear", ZoneKind.Ears, "j_mimi_r", 0.035f, 3.0f, 0.35f, 0f, 90f, 0f, 1.0f, 0f, 25f, 0f, 0f, Array.Empty<string>(),
            Chains: new[] { new[] { "j_zera_a_r", "j_zera_b_r" }, new[] { "j_zerb_a_r", "j_zerb_b_r" }, new[] { "j_zerc_a_r", "j_zerc_b_r" },
                new[] { "j_zerd_a_r", "j_zerd_b_r" }, new[] { "j_mimi_r" } }),
        new("Tail", ZoneKind.Tail, "n_sippo_a", 0.04f, 1.8f, 0.45f, 0f, 240f, 0f, 1.0f, 0f, 35f, 0f, 0f, Array.Empty<string>(),
            Chains: new[] { new[] { "n_sippo_a", "n_sippo_b", "n_sippo_c", "n_sippo_d", "n_sippo_e" },
                new[] { "j_sippo_a", "j_sippo_b", "j_sippo_c", "j_sippo_d", "j_sippo_e" } }),
        // hair: a lock pulled bends like an ear, softer and calmer. Its chains aren't fixed - each character's hair bones
        // are found as it's drawn (LooseChains: HairChains) and one lock at a time is pulled. Last, so the others keep
        // their numbers (sync sends them)
        new("Hair", ZoneKind.Hair, "j_kao", 0.035f, 2.2f, 0.45f, 0f, 70f, 0f, 1.0f, 0f, 20f, 0f, 0f, Array.Empty<string>(),
            Chains: Array.Empty<string[]>()),
    };

    /// <summary>The zone of someone's left (0) / right (1) hand; which hand a hand zone is.</summary>
    public static int HandZone(int side) => Array.FindIndex(All, z => z.Kind == ZoneKind.Hand && z.Bone.EndsWith(side == 0 ? "_l" : "_r", StringComparison.Ordinal));
    public static int HandSideOf(int zone) => All[zone].Bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : 1;

    /// <summary>The "anywhere on the body" zone's number.</summary>
    public static readonly int SkinZone = Array.FindIndex(All, z => z.Kind == ZoneKind.Skin);

    /// <summary>Skin a hand can rest on (without pulling): the torso, the thighs, the rest of the body.</summary>
    public static bool Touchable(ZoneKind kind) => kind is ZoneKind.Body or ZoneKind.Skin or ZoneKind.Thighs or ZoneKind.Belly;

    /// <summary>A part that's grabbed when clicked, but that a hand already resting on the skin slides on over (Plugin.GlidesOn:
    /// which hand, on whom).</summary>
    public static bool GlidesOver(ZoneKind kind) => kind is ZoneKind.Butt or ZoneKind.Breasts;

    /// <summary>"Rue belly": the belly's own soft bones (iv_fukubu_phys, with its left and right ones carried along)
    /// instead of the lower spine. They sit in the flesh, so they slide and bulge (a turn round themselves barely shows).</summary>
    public static ZoneDef RueBelly =   // (not readonly: the tuning window can change it)
        new("Belly", ZoneKind.Belly, "iv_fukubu_phys", 0.12f, 2.2f, 0.2f, 0.07f, 8f, 1.0f, 0.3f, 1.3f, 4f, 0.07f, 0.04f,
            new[] { "iv_fukubu_phys_l", "iv_fukubu_phys_r", "ya_fukubu_phys" }, FingerAngle: 90f);

    /// <summary>"Thigh jiggle bones": the soft bones inside the thighs (iv_daitai_phys) instead of the leg's thigh bone.
    /// They slide and bulge, like the builder's soft thigh part (which slides them up to 3 cm).</summary>
    public static readonly ZoneDef[] SoftThighs = {
        new("Left thigh", ZoneKind.Thighs, "iv_daitai_phys_l", 0.09f, 4f, 0.28f, 0.03f, 8f, 1.0f, 0.3f, 0.8f, 6f, 0.05f, 0.03f, ThighFlesh("l")[1..], PullLimit: 0.3f, FingerAngle: 180f),
        new("Right thigh", ZoneKind.Thighs, "iv_daitai_phys_r", 0.09f, 4f, 0.28f, 0.03f, 8f, 1.0f, 0.3f, 0.8f, 6f, 0.05f, 0.03f, ThighFlesh("r")[1..], PullLimit: 0.3f, FingerAngle: 180f),
    };
}

/// <summary>One of a part's numbers, for the tuning window: what it's called, how far it goes, and the part with another one.</summary>
/// <param name="Shown">it's shown this much bigger (100: in cm, in percent)</param>
public sealed record ZoneNumber(string Group, string Label, float Least, float Most, string Format, string Tip,
    Func<ZoneDef, float> Get, Func<ZoneDef, float, ZoneDef> With, float Shown = 1f) {
    public static readonly ZoneNumber[] All = {
        new("Feel", "Bounce speed (Hz)", 0.3f, 8f, "%.2f", "How fast it wobbles (before the Bounce speed setting).", z => z.Frequency, (z, to) => z with { Frequency = to }),
        new("Feel", "Damping", 0.02f, 1f, "%.2f", "0 = wobbles forever, 1 = no wobble at all.", z => z.Damping, (z, to) => z with { Damping = to }),
        new("Grab", "Pull limit (%)", 5f, 300f, "%.0f", "This part's share of the Pull limit setting.", z => z.PullLimit, (z, to) => z with { PullLimit = to }, 100f),
        new("Grab", "Max slide (cm)", 0f, 20f, "%.1f", "How far the bone itself can be moved.", z => z.MaxPull, (z, to) => z with { MaxPull = to }, 100f),
        new("Grab", "Max angle (deg)", 0f, 120f, "%.0f", "How far it can tilt / twist / bend.", z => z.MaxAngle, (z, to) => z with { MaxAngle = to }),
        new("Grab", "Slide share", 0f, 2f, "%.2f", "How much of a drag moves it.", z => z.MoveShare, (z, to) => z with { MoveShare = to }),
        new("Grab", "Tilt share", 0f, 3f, "%.2f", "How much of a drag tilts / twists / bends it.", z => z.TiltShare, (z, to) => z with { TiltShare = to }),
        new("Grab", "Squeeze (%)", 0f, 20f, "%.1f", "How much it squashes while held.", z => z.Squeeze, (z, to) => z with { Squeeze = to }, 100f),
        new("Slap", "Push (m/s)", 0f, 5f, "%.2f", "How hard a slap pushes it.", z => z.SlapKick, (z, to) => z with { SlapKick = to }),
        new("Slap", "Swing (deg)", 0f, 60f, "%.0f", "How much a slap swings / twists it.", z => z.SlapSpin, (z, to) => z with { SlapSpin = to }),
        new("Slap", "Bulge (%)", 0f, 30f, "%.1f", "How much a slap squashes it (it springs back out).", z => z.SlapBulge, (z, to) => z with { SlapBulge = to }, 100f),
        new("Hand grab", "Finger direction (deg)", -180f, 180f, "%.0f", "Where the fingers point when a hand grabs this part: 0 = up the body, 90 = toward the middle, 180 = down.",
            z => z.FingerAngle, (z, to) => z with { FingerAngle = to }),
        new("Circle", "Circle size (m)", 0.02f, 0.3f, "%.3f", "The circle's radius on a normal-sized character.", z => z.Radius, (z, to) => z with { Radius = to }),
    };
}

/// <summary>Computes spring drag offsets, tilt and twist targets, slap impulses, and shaft bend clamps for body zones.</summary>
public static class GrabRules {
    /// <summary>
    /// Where a grab dragged to (model space, from where it was grabbed) becomes the bone's targets: a location
    /// (soft-limited to the zone's pull) and a tilt that leans the bone's outside toward the pull.
    /// </summary>
    public static (Vector3 Offset, Vector3 Turn) GrabTargets(ZoneDef zone, Vector3 pull, Vector3 outward, Vector3 spinAxis, float size, float strength, float leverAt = 0) {
        strength *= zone.PullLimit;
        var max = zone.MaxPull * size * strength;
        var offset = BoneSpring.SoftLimit(pull * zone.MoveShare, max);
        // (an ear / the tail: taken further out, the same pull turns it less - like a real lever)
        var lever = leverAt > 0 ? MathF.Max(0.03f, leverAt * 0.6f) : MathF.Max(0.05f, zone.Radius * size);
        if(zone.Twist && spinAxis.LengthSquared() > 1e-6f) {
            // a thigh (or the belly) turns round itself: dragging across it rolls it, like turning a cylinder by its surface
            var axis = Vector3.Normalize(spinAxis);
            var across = Vector3.Cross(axis, outward);
            if(across.LengthSquared() < 1e-6f) return (offset, Vector3.Zero);
            var angle = Vector3.Dot(pull, Vector3.Normalize(across)) / lever * zone.TiltShare;
            var limit = zone.MaxAngle * MathF.PI / 180 * strength;
            return (offset, axis * limit * MathF.Tanh(angle / MathF.Max(limit, 1e-4f)));
        }
        var tilt = Vector3.Cross(outward, pull) / lever * zone.TiltShare;
        if(zone.Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) return (offset, BoneSpring.Limit(tilt, zone.MaxAngle * MathF.PI / 180));
        if(zone.Chains != null) return (offset, BoneSpring.Limit(tilt, 179f * MathF.PI / 180));   // limited by ClampBend
        var maxTurn = zone.MaxAngle * MathF.PI / 180 * strength;
        return (offset, BoneSpring.SoftLimit(tilt, maxTurn));
    }

    /// <summary>A slap: a push into the body, a wobble round the bone and a squash that springs back out.</summary>
    public static void Slap(BoneSpring spring, Vector3 into, Vector3 outward, Vector3 spinAxis, float size, float strength, Random random) {
        var zone = spring.Zone;
        if(into.LengthSquared() < 1e-8f) into = -outward;
        into = Vector3.Normalize(into);
        var kick = zone.SlapKick * size * strength * (0.85f + 0.3f * random.NextSingle());
        var push = into * kick;
        var spin = zone.SlapSpin * MathF.PI / 180 * strength * 2 * MathF.PI * zone.Frequency * (0.8f + 0.4f * random.NextSingle());
        var squash = zone.SlapBulge * strength * 2 * MathF.PI * zone.Frequency;
        if(zone.Twist && spinAxis.LengthSquared() > 1e-6f) {
            // a thigh (or the belly) only twists round itself, the way the slap pushes its surface
            var axis = Vector3.Normalize(spinAxis);
            var across = Vector3.Cross(axis, outward);
            var way = across.LengthSquared() > 1e-6f ? MathF.Sign(Vector3.Dot(into, across)) : 0;
            if(way == 0) way = random.Next(2) == 0 ? 1 : -1;
            spring.Slap(push, default, axis * spin * way, squash);
            return;
        }
        var lean = Vector3.Cross(outward, into);
        if(zone.Chains != null) {
            // a chain only swings away from the slap (its links whip after it)
            spring.Slap(push, lean.LengthSquared() > 1e-6f ? Vector3.Normalize(lean) * spin : default, default, 0);
            return;
        }
        var swing = lean.LengthSquared() > 1e-6f ? Vector3.Normalize(lean) * spin * 0.6f : default;
        var twist = spinAxis.LengthSquared() > 1e-6f ? Vector3.Normalize(spinAxis) * spin * (random.Next(2) == 0 ? 1 : -1) : default;
        spring.Slap(push, swing, twist, squash);
    }

    /// <summary>How far a chain (the penis) may bend each way, degrees: barely up (it would go into the belly),
    /// a long way down, and well to the sides.</summary>
    public static float BendUp = 70f, BendDown = 150f, BendSide = 100f;   // (the tuning window can change them)

    /// <summary>A chain's bend (model axis times radians) kept inside its limits relative to the body's up.
    /// Twist is free. True if the spring hit a limit.</summary>
    public static bool ClampBend(ref Vector3 turn, Vector3 dir, Vector3 up) {
        if(dir.LengthSquared() < 1e-8f || up.LengthSquared() < 1e-8f) return false;
        dir = Vector3.Normalize(dir);
        if(Vector3.Cross(dir, up).LengthSquared() < 1e-6f) return false;
        var (across, top) = ArmPlacer.GripFrame(dir, up, dir);
        const float rad = MathF.PI / 180;
        var pitch = Vector3.Dot(turn, -across);
        var side = Vector3.Dot(turn, top);
        var swing = new Vector3(0, pitch, side) / rad;
        var range = new JointLimit(default, new(-BendDown, BendUp), new(-BendSide, BendSide));
        var kept = JointLimits.Clamp(range, swing, default);
        if(kept == swing) return false;
        if(kept.Y != swing.Y) pitch = kept.Y * rad;
        if(kept.Z != swing.Z) side = kept.Z * rad;
        turn = -across * pitch + top * side + dir * Vector3.Dot(turn, dir);
        return true;
    }

    /// <summary>
    /// The smallest world move that shifts a point on screen by <paramref name="screenMove"/>, given how the screen
    /// moves for a small step along each world axis (<paramref name="perX"/>...): it lies flat to the camera.
    /// </summary>
    public static Vector3 ScreenToWorldMove(Vector2 perX, Vector2 perY, Vector2 perZ, Vector2 screenMove) {
        // J = [perX perY perZ] (2x3); move = J^T (J J^T)^-1 screenMove
        float a = perX.X * perX.X + perY.X * perY.X + perZ.X * perZ.X;
        float b = perX.X * perX.Y + perY.X * perY.Y + perZ.X * perZ.Y;
        float d = perX.Y * perX.Y + perY.Y * perY.Y + perZ.Y * perZ.Y;
        var det = a * d - b * b;
        if(MathF.Abs(det) < 1e-12f) return Vector3.Zero;
        var u = (d * screenMove.X - b * screenMove.Y) / det;
        var v = (-b * screenMove.X + a * screenMove.Y) / det;
        return new Vector3(perX.X * u + perX.Y * v, perY.X * u + perY.Y * v, perZ.X * u + perZ.Y * v);
    }
}
