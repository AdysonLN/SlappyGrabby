using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using static GrabbySlappy.DangleJoints;

namespace GrabbySlappy;

// Limp parts on yourself (/slappy dangle), picked part by part - arms, legs, torso, hips. Each one a weight on a rod
// from what it hangs on, left to gravity: the animation no longer moves it - only as far as the joint goes from where the
// animation would have it. A back slumps forward (drawn there - it'd only topple and spin, left to gravity). Pairs see it (which parts are sent).
internal sealed class Dangles(Scene scene, LineUps lineUps, Dictionary<string, RemotePlayer> remotes, ActorSettings actorSettings, Dangles.Others others) {
    // (Stroking: null if no hand has it)
    internal sealed record Others(Func<nint, bool> MineFor, Func<nint, bool> IsActor,
        Func<nint, bool> Carried, Func<nint, int, bool?> Stroking, Func<nint, bool[]> BusyHands, float LooseWithin,
        Func<bool> SceneMode, Func<bool> InPvPMatch, Func<bool> InCutscene);

    internal const int LooseArms = 1, LooseLegs = 2, LooseTorso = 8, LooseHips = 16, LoosePenis = 32;   // (4: was the head - left unused, old settings may still have it)
    internal const int LooseHead = 64, LooseHands = 128, LooseFingers = 256, LooseFeet = 512, LooseTail = 1024;
    internal const int LooseAll = LooseArms | LooseLegs | LooseTorso | LooseHips | LoosePenis | LooseHead | LooseHands | LooseFingers | LooseFeet | LooseTail;
    private const int LooseParts = 11;
    internal const int LooseSided = LooseArms | LooseLegs | LooseHands | LooseFingers | LooseFeet;   // (a left one and a right one)

    /// <summary>The sides left out, as bits beside the parts' (not among them): a left one's 16 up, a right one's 21 up.</summary>
    private static int DangleSideBits(int noLeft, int noRight) => ((noLeft & LooseSided) << 16) | ((noRight & LooseSided) << 21);
    private static int MySideBits(Settings config) => DangleSideBits(config.DangleNoLeft, config.DangleNoRight);   // (how many strengths: one per bit, 4's unused)

    /// <summary>One limp part: the bone, what its end is (two: halfway between), how fast its swinging dies down, how
    /// far off the animation it may get (degrees - a joint's reach, nothing more), and - a back, a head: it stands up off
    /// what it hangs on, so gravity would only tip it over the edge and spin it round its reach - how hard it's drawn to
    /// slumped forward instead (none: it hangs).</summary>
    private readonly record struct LooseSpec(int Part, string Bone, string Tip, float Damp, float Most, float Slump = 0f, string Tip2 = "", string Hinge = "", bool Short = false);

    // (parents first: a part's swing takes what hangs on it along, which then hangs from there)
    private static readonly LooseSpec[] LooseSpecs = {
        new(LooseTorso, "j_sebo_a", "j_kubi", 5f, 40f, 30f),
        // (the head: it sits up on the neck - drawn slumped forward, as the back is)
        new(LooseHead, "j_kubi", "j_kao", 4f, 50f, 20f, Short: true),   // (worked out on the body, as the hands are: in the world, each jolt of the neck threw it about)
        new(LooseHips, "j_kosi", "j_asi_b_l", 4f, 45f, 0f, "j_asi_b_r"),
        // (the tail: link by link, hanging)
        new(LooseTail, "n_sippo_a", "n_sippo_b", 3.5f, 70f),
        new(LooseTail, "n_sippo_b", "n_sippo_c", 3.2f, 60f),
        new(LooseTail, "n_sippo_c", "n_sippo_d", 3f, 60f),
        new(LooseTail, "n_sippo_d", "n_sippo_e", 3f, 60f),
        new(LooseArms, "j_ude_a_l", "j_ude_b_l", 1.6f, 170f),
        new(LooseArms, "j_ude_a_r", "j_ude_b_r", 1.6f, 170f),
        new(LooseArms, "j_ude_b_l", "j_te_l", 1.8f, 150f),
        new(LooseArms, "j_ude_b_r", "j_te_r", 1.8f, 150f),
        // (the hands at the wrist, then the fingers - short: a spring back toward the animation, the slider loosening it)
        new(LooseHands, "j_te_l", "j_naka_a_l", 2f, 70f, Short: true),
        new(LooseHands, "j_te_r", "j_naka_a_r", 2f, 70f, Short: true),
        new(LooseFingers, "j_hito_a_l", "j_hito_b_l", 2f, 60f, Short: true),
        new(LooseFingers, "j_hito_b_l", "iv_hito_c_l", 2f, 60f, Short: true),
        new(LooseFingers, "j_naka_a_l", "j_naka_b_l", 2f, 60f, Short: true),
        new(LooseFingers, "j_naka_b_l", "iv_naka_c_l", 2f, 60f, Short: true),
        new(LooseFingers, "j_kusu_a_l", "j_kusu_b_l", 2f, 60f, Short: true),
        new(LooseFingers, "j_kusu_b_l", "iv_kusu_c_l", 2f, 60f, Short: true),
        new(LooseFingers, "j_ko_a_l", "j_ko_b_l", 2f, 60f, Short: true),
        new(LooseFingers, "j_ko_b_l", "iv_ko_c_l", 2f, 60f, Short: true),
        new(LooseFingers, "j_oya_a_l", "j_oya_b_l", 2f, 50f, Short: true),
        new(LooseFingers, "j_hito_a_r", "j_hito_b_r", 2f, 60f, Short: true),
        new(LooseFingers, "j_hito_b_r", "iv_hito_c_r", 2f, 60f, Short: true),
        new(LooseFingers, "j_naka_a_r", "j_naka_b_r", 2f, 60f, Short: true),
        new(LooseFingers, "j_naka_b_r", "iv_naka_c_r", 2f, 60f, Short: true),
        new(LooseFingers, "j_kusu_a_r", "j_kusu_b_r", 2f, 60f, Short: true),
        new(LooseFingers, "j_kusu_b_r", "iv_kusu_c_r", 2f, 60f, Short: true),
        new(LooseFingers, "j_ko_a_r", "j_ko_b_r", 2f, 60f, Short: true),
        new(LooseFingers, "j_ko_b_r", "iv_ko_c_r", 2f, 60f, Short: true),
        new(LooseFingers, "j_oya_a_r", "j_oya_b_r", 2f, 50f, Short: true),
        new(LooseLegs, "j_asi_a_l", "j_asi_b_l", 2.2f, 100f),
        new(LooseLegs, "j_asi_a_r", "j_asi_b_r", 2.2f, 100f),
        // (the knees: a hinge off the thigh - they only bend the way a knee bends, never past straight)
        new(LooseLegs, "j_asi_b_l", "j_asi_d_l", 2.2f, 120f, Hinge: "j_asi_a_l"),
        new(LooseLegs, "j_asi_b_r", "j_asi_d_r", 2.2f, 120f, Hinge: "j_asi_a_r"),
        // (the feet at the ankle)
        new(LooseFeet, "j_asi_d_l", "j_asi_e_l", 2.2f, 45f, Short: true),
        new(LooseFeet, "j_asi_d_r", "j_asi_e_r", 2.2f, 45f, Short: true),
        // (the penis: link by link down its chain - the erect one only; the soft one has its own physics)
        new(LoosePenis, "iv_ochinko_a", "iv_ochinko_b", 2.6f, 35f),
        new(LoosePenis, "iv_ochinko_b", "iv_ochinko_c", 2.4f, 30f),
        new(LoosePenis, "iv_ochinko_c", "iv_ochinko_d", 2.2f, 30f),
        new(LoosePenis, "iv_ochinko_d", "iv_ochinko_e", 2.0f, 30f),
        new(LoosePenis, "iv_ochinko_e", "iv_ochinko_f", 1.8f, 30f),
    };

    /// <summary>How far these joints go in the game's own animations (emote record: each bone's turn off its rest pose
    /// against its parent, about its rest axes X, Y, Z - degrees): the new loose parts kept inside them, a little spare.</summary>
    private static readonly Dictionary<string, (Vector3 Min, Vector3 Max)> LooseLimits = new() {
        ["j_kubi"] = (new(-42, -40, -56), new(52, 41, 52)),
        ["j_te_l"] = (new(-120, -79, -70), new(115, 78, 62)),
        ["j_asi_d_l"] = (new(-44, -39, -62), new(55, 65, 58)),
        ["j_asi_e_l"] = (new(-7, -34, -56), new(5, 22, 32)),
        ["j_hito_a_l"] = (new(-20, -30, -97), new(32, 10, 31)),
        ["j_hito_b_l"] = (new(0, 0, -140), new(0, 0, 15)),
        ["j_naka_a_l"] = (new(-22, -10, -102), new(10, 16, 27)),
        ["j_naka_b_l"] = (new(0, 0, -139), new(0, 0, 15)),
        ["j_kusu_a_l"] = (new(-32, -14, -104), new(17, 25, 24)),
        ["j_kusu_b_l"] = (new(0, 0, -150), new(0, 0, 15)),
        ["j_ko_a_l"] = (new(-35, -18, -113), new(25, 45, 27)),
        ["j_ko_b_l"] = (new(0, 0, -144), new(0, 0, 15)),
        ["j_oya_a_l"] = (new(-41, -35, -47), new(49, 38, 30)),
        ["j_oya_b_l"] = (new(0, 0, -110), new(0, 0, 15)),
        ["j_te_r"] = (new(-122, -68, -51), new(127, 86, 56)),
        ["j_asi_d_r"] = (new(-51, -59, -64), new(53, 53, 70)),
        ["j_asi_e_r"] = (new(-5, -22, -61), new(4, 34, 32)),
        ["j_hito_a_r"] = (new(-27, -10, -95), new(22, 37, 51)),
        ["j_hito_b_r"] = (new(0, 0, -135), new(0, 0, 15)),
        ["j_naka_a_r"] = (new(-16, -16, -95), new(16, 13, 54)),
        ["j_naka_b_r"] = (new(0, 0, -132), new(0, 0, 15)),
        ["j_kusu_a_r"] = (new(-13, -25, -98), new(29, 11, 57)),
        ["j_kusu_b_r"] = (new(0, 0, -150), new(0, 0, 15)),
        ["j_ko_a_r"] = (new(-14, -45, -113), new(40, 18, 55)),
        ["j_ko_b_r"] = (new(0, 0, -144), new(0, 0, 15)),
        ["j_oya_a_r"] = (new(-30, -40, -48), new(41, 34, 34)),
        ["j_oya_b_r"] = (new(0, 0, -114), new(0, 0, 15)),
        ["n_sippo_a"] = (new(-62, -52, -58), new(33, 68, 86)),
        ["n_sippo_b"] = (new(-48, -62, -60), new(53, 60, 60)),
        ["n_sippo_c"] = (new(-33, -60, -60), new(61, 60, 62)),
        ["n_sippo_d"] = (new(-85, -60, -57), new(52, 63, 75)),
        ["n_sippo_e"] = (new(0, -5, -5), new(0, 5, 5)),
    };

    private struct Limp { public Vector3 At, Speed, PivotWas, WorldWas, WorldSpeed, Shove; public bool On; }

    private sealed class LooseRun {
        public Body Body = null!;
        public int Mask;
        public double Seen;
        public readonly Limp[] Parts = new Limp[LooseSpecs.Length];
    }

    /// <summary>A way the loose parts move (picked at the top of Loose Limbs, sent to pairs): each against Default -
    /// gravity, how thick the air is (damping), how far a joint may swing, how hard a back / head slumps, how stiffly a
    /// short part (hands, fingers, feet, penis) springs back, how much the body's jolts swing it, its top speed (m/s).</summary>
    internal readonly record struct LooseStyle(string Name, string Tip, float Gravity, float Damp, float Reach, float Slump, float Stiff, float Shove, float MaxSpeed);
    private static readonly LooseStyle[] LooseStyles = {
        // (the first: what everyone has until they pick another)
        new("Floaty", "Slow drifting, as if underwater.", 0.35f, 2.4f, 1.1f, 0.6f, 0.5f, 0.5f, 1.2f),
        new("Classic", "As loose limbs first were.", 1f, 1f, 1f, 1f, 1f, 1f, 3f),
        new("Ragdoll", "Heavy and floppy - swings wide and slumps hard.", 1.3f, 0.55f, 1.25f, 1.5f, 0.6f, 1.2f, 4f),
        new("Heavy", "Sags fast and barely bounces.", 1.7f, 1.6f, 0.9f, 1.6f, 1.3f, 0.6f, 2f),
        new("Bouncy", "Springy - keeps swinging after you stop.", 1f, 0.35f, 1f, 1f, 0.7f, 1.8f, 5f),
        new("Subtle", "Small, stiff movement - barely off the animation.", 1f, 2f, 0.55f, 0.7f, 2.5f, 0.5f, 2f),
        new("Jelly", "Very wobbly, the short parts most of all.", 0.9f, 0.5f, 1.15f, 1f, 0.35f, 2.2f, 5f),
    };
    internal static ReadOnlySpan<LooseStyle> DangleStyles => LooseStyles;
    internal static string[] DangleStyleNames() => Array.ConvertAll(LooseStyles, s => s.Name);
    private static LooseStyle LooseStyleOf(int index) => LooseStyles[Math.Clamp(index, 0, LooseStyles.Length - 1)];

    internal const float LimpGravity = 9.8f;
    private const float LimpHeldDamp = 22f;   // (at none of its strength: this much thicker - moving barely swings it)

    /// <summary>One limp part, a frame on: a weight on a rod from what it hangs on - only gravity (and its lean) pull it.
    /// Its strength: how much moving about swings it - at full, it flails; less, the air holds it thicker, it's carried
    /// along with what it hangs on and only sinks down. Where its end is now (world).</summary>
    private static Vector3 LimpStep(ref Limp part, in LooseSpec spec, Vector3 pivot, Vector3 posedEnd, float length, Vector3 forward, float strength, float dt, in LooseStyle style) {
        if(!part.On || Vector3.Distance(part.At, pivot) > length * 2.5f + 0.3f || Vector3.Distance(part.PivotWas, pivot) > 1f ||
           !float.IsFinite(part.At.X) || !float.IsFinite(part.Speed.X)) {
            part = new Limp { At = posedEnd, PivotWas = pivot, On = true };
            return posedEnd;
        }
        var pivotSpeed = (pivot - part.PivotWas) / dt;
        part.PivotWas = pivot;
        // (past full: the air thinner still - it swings longer and freer)
        var damp = (spec.Damp + LimpHeldDamp * (1f - MathF.Min(strength, 1f))) / MathF.Max(strength, 1f) * style.Damp;
        // (a back / head drawn to slumped: never less than just enough to settle there - with less it overshot, came back,
        // overshot, ran into its joint's reach and was thrown about: the head going wild in the springier styles)
        if(spec.Slump > 0f) damp = MathF.Max(damp, 2f * MathF.Sqrt(spec.Slump * style.Slump));
        var gravity = new Vector3(0, -LimpGravity * style.Gravity, 0);
        var slumped = Vector3.Zero;
        if(spec.Slump > 0f) {
            // (where it slumps to: the animation's way, tipped forward most of its reach)
            var side = Vector3.Cross(Vector3.UnitY, forward);
            var up = posedEnd - pivot;
            if(side.LengthSquared() > 1e-6f && up.LengthSquared() > 1e-8f)
                slumped = pivot + Vector3.Transform(up, Quaternion.CreateFromAxisAngle(Vector3.Normalize(side), spec.Most * 0.8f * MathF.PI / 180));
            else slumped = posedEnd;
        }
        const int steps = 3;
        var h = dt / steps;
        for(var n = 0; n < steps; n++) {
            var pull = (spec.Slump > 0f ? (slumped - part.At) * spec.Slump * style.Slump : gravity) - (part.Speed - pivotSpeed) * damp;
            part.Speed += pull * h;
            var was = part.At;
            part.At += part.Speed * h;
            var arm = part.At - pivot;
            var far = arm.Length();
            if(far > 1e-4f) part.At = pivot + arm / far * length;
            part.Speed = (part.At - was) / h;
            var fast = part.Speed.Length();
            if(style.MaxSpeed != 3f && fast > style.MaxSpeed * 4f) part.Speed *= style.MaxSpeed * 4f / fast;   // (Classic: no cap here, as ever)
        }
        return part.At;
    }

    /// <summary>A short part (the penis), a frame on - worked out on the body itself, not in the world: walking or
    /// running along doesn't drag it behind (a rod that short would only be flung round and round); only the body's
    /// jolts - speeding up, stopping, the bounce of each step - and gravity swing it, and a spring draws it back toward
    /// how the animation has it (the weaker it's set, the stronger). Where its end is now (world).</summary>
    private static Vector3 LimpStepShort(ref Limp part, Vector3 pivotWorld, Vector3 posedWorld, float length, Vector3 rootAt, Quaternion rootTurn, float strength, float dt, in LooseStyle style, bool held = false, float slump = 0f) {
        var toBody = Quaternion.Inverse(rootTurn);
        var pivot = Vector3.Transform(pivotWorld - rootAt, toBody);
        var posed = Vector3.Transform(posedWorld - rootAt, toBody);
        // (a head: drawn to slumped forward this far - turned about the body's own side - rather than to as it's animated)
        if(slump > 0f) posed = pivot + Vector3.Transform(posed - pivot, Quaternion.CreateFromAxisAngle(Vector3.UnitX, slump * style.Slump));
        if(!part.On || Vector3.Distance(part.PivotWas, pivot) > 0.25f || Vector3.Distance(part.WorldWas, pivotWorld) > 1f ||
           !float.IsFinite(part.At.X) || !float.IsFinite(part.Speed.X) || !float.IsFinite(part.Shove.X)) {
            part = new Limp { At = posed, PivotWas = pivot, WorldWas = pivotWorld, On = true };
            return posedWorld;
        }
        // (the jolt: how much the spot it hangs on sped up or slowed this frame - smoothed, and never more than a hard stop)
        var worldSpeed = (pivotWorld - part.WorldWas) / dt;
        var jolt = (worldSpeed - part.WorldSpeed) / dt;
        part.WorldWas = pivotWorld;
        part.WorldSpeed = worldSpeed;
        part.Shove = Vector3.Lerp(part.Shove, jolt, 1f - MathF.Exp(-dt * 15f));
        var shove = part.Shove.Length() > 25f ? part.Shove * (25f / part.Shove.Length()) : part.Shove;
        // (and how the spot moved on the body itself - the part above it swinging)
        var pivotMoved = pivot - part.PivotWas;
        part.PivotWas = pivot;
        part.At += pivotMoved;
        if(held) {
            // (held: kept where it hung - nothing swings it)
            part.Speed = Vector3.Zero;
            part.Shove = Vector3.Zero;
            var heldArm = part.At - pivot;
            if(heldArm.LengthSquared() > 1e-10f) part.At = pivot + Vector3.Normalize(heldArm) * length;
            return rootAt + Vector3.Transform(part.At, rootTurn);
        }
        var gravity = Vector3.Transform(new Vector3(0, -LimpGravity * style.Gravity * (slump > 0f ? 0.35f : 1f), 0), toBody);
        var push = gravity - Vector3.Transform(shove, toBody) * 0.6f * MathF.Max(strength, 1f) * style.Shove;
        // (past full: the spring weaker still - floppier)
        var stiff = (strength <= 1f ? 30f + (1f - strength) * 300f : 30f / (strength * strength)) * style.Stiff;
        var damp = 2f * MathF.Sqrt(stiff) * 0.6f * MathF.Sqrt(style.Damp);
        const int steps = 4;
        var h = dt / steps;
        for(var n = 0; n < steps; n++) {
            var pull = push + (posed - part.At) * stiff - part.Speed * damp;
            part.Speed += pull * h;
            var was = part.At;
            part.At += part.Speed * h;
            var arm = part.At - pivot;
            var far = arm.Length();
            if(far > 1e-5f) part.At = pivot + arm / far * length;
            part.Speed = (part.At - was) / h;
            var fast = part.Speed.Length();
            if(fast > style.MaxSpeed) part.Speed *= style.MaxSpeed / fast;
        }
        return rootAt + Vector3.Transform(part.At, rootTurn);
    }

    // (floating: arms, hands, legs, feet and head hang loose - the Floaty style, whatever their own loose limbs are)
    private const int BalloonLoose = LooseArms | LooseHands | LooseLegs | LooseFeet | LooseHead;
    private static readonly float[] BalloonLooseStrength = { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };
    private static int BalloonLooseStyle => Array.FindIndex(LooseStyles, s => s.Name == "Floaty");

    private readonly Dictionary<nint, LooseRun> looseRuns = ByAddress.Map<LooseRun>();
    private readonly Dictionary<int, hkQsTransformf> looseStarts = new();
    private readonly HashSet<int> looseTouched = new();
    private readonly HashSet<int> looseTree = new();

    internal static string DangleState(Settings config) {
        if((config.DangleParts & LooseAll) == 0 || !config.Enabled) return string.Empty;
        var s = DangleStrengths(config);
        return FormattableString.Invariant($",\"dg\":{config.DangleParts & LooseAll},\"dgs\":[{string.Join(",", Array.ConvertAll(s, v => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)))}]") +
            (config.DangleStyle > 0 ? $",\"dgy\":{Math.Clamp(config.DangleStyle, 0, LooseStyles.Length - 1)}" : string.Empty) +
            ((config.DangleNoLeft & LooseSided) != 0 ? $",\"dgl\":{config.DangleNoLeft & LooseSided}" : string.Empty) +
            ((config.DangleNoRight & LooseSided) != 0 ? $",\"dgr\":{config.DangleNoRight & LooseSided}" : string.Empty);
    }

    /// <summary>How limp each part is (0 to 2), one per bit: arms, legs, (unused), torso, hips, penis, head, hands, fingers, feet, tail.</summary>
    internal static float[] DangleStrengths(Settings config) {
        if(config.DangleStrength is not { Length: LooseParts }) {
            var all = new[] { 0.5f, 0.6f, 1f, 1f, 1f, 0.7f, 0.7f, 0.6f, 0.6f, 0.5f, 0.8f };
            if(config.DangleStrength != null) for(var i = 0; i < Math.Min(config.DangleStrength.Length, LooseParts); i++) all[i] = config.DangleStrength[i];
            config.DangleStrength = all;
        }
        return config.DangleStrength;
    }

    internal static void ReceiveDangle(RemotePlayer remote, JsonElement d) {
        remote.Dangles.Dangle = d.TryGetProperty("dg", out var parts) && parts.ValueKind == JsonValueKind.Number && parts.TryGetInt32(out var mask) ? mask & LooseAll : 0;
        var strength = new float[LooseParts];
        Array.Fill(strength, 1f);
        if(d.TryGetProperty("dgs", out var list) && list.ValueKind == JsonValueKind.Array) {
            var i = 0;
            foreach(var v in list.EnumerateArray()) {
                if(i >= LooseParts) break;
                if(v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var f) && float.IsFinite(f)) strength[i] = Math.Clamp(f, 0f, 2f);
                i++;
            }
        }
        remote.Dangles.DangleStrength = strength;
        int SideOff(string key) => d.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var bits) ? bits : 0;
        remote.Dangles.DangleSides = DangleSideBits(SideOff("dgl"), SideOff("dgr"));
        remote.Dangles.DangleStyle = d.TryGetProperty("dgy", out var st) && st.ValueKind == JsonValueKind.Number && st.TryGetInt32(out var styleAt) ? Math.Clamp(styleAt, 0, LooseStyles.Length - 1) : 0;
    }

    private readonly Dictionary<nint, LooseRun> looseRunsPenis = ByAddress.Map<LooseRun>();

    /// <summary>The bone update: your loose parts, and your pairs'. The penis first of all (before grabs): a hand that
    /// takes it takes it where it hangs - the rest after the hands, the leash, the carry.</summary>
    internal void ApplyDangle(bool penis, Settings config, Balloons balloons) {
        var runs = penis ? looseRunsPenis : looseRuns;
        if(!config.Enabled) { runs.Clear(); return; }
        var now = clock.Elapsed.TotalSeconds;
        var only = penis ? LoosePenis : LooseAll & ~LoosePenis;
        // (a balloon: its arms, legs, head hang loose as a ragdoll - not as its own are set)
        using var lent = Spare.List(out List<nint> dangling);
        balloons.Dangling(dangling);
        foreach(var floating in dangling)
            if(Presence.Has(floating)) DangleOne(floating, BalloonLoose & only, BalloonLooseStrength, now, runs, Math.Max(BalloonLooseStyle, 0));
        if(SelfActor() is { } self && others.MineFor(self.Address) && !balloons.Dangles(self.Address)) DangleOne(self.Address, others.InPvPMatch() ? 0 : (config.DangleParts & only) | MySideBits(config), DangleStrengths(config), now, runs, config.DangleStyle);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && (remote.Dangles.Dangle & only) != 0 && !balloons.Dangles(remote.Owner) && Presence.Has(remote.Owner)) DangleOne(remote.Owner, (remote.Dangles.Dangle & only) | remote.Dangles.DangleSides, remote.Dangles.DangleStrength, now, runs, remote.Dangles.DangleStyle);
        // (GPose: actors with their own settings - their dangling as they're set; and, out of it, actors of your own)
        if(others.SceneMode() && !others.InPvPMatch())
            foreach(var style in actorSettings.Styles)
                if(style.Owner != 0 && (style.Dangles.Dangle & only) != 0 && Presence.Has(style.Owner)) DangleOne(style.Owner, (style.Dangles.Dangle & only) | style.Dangles.DangleSides, style.Dangles.DangleStrength, now, runs, style.Dangles.DangleStyle);
        // (on the NPCs nearby too, as you have it set - and the actors in a cutscene: the nearest few to the camera)
        if(config.DangleNpcs && !others.InPvPMatch() && (config.DangleParts & only) != 0) {
            var cutscene = others.InCutscene() && !Client.IsGPosing;
            foreach(var (npc, _) in DangleNpcsNear(cutscene)) if(!balloons.Dangles(npc)) DangleOne(npc, (config.DangleParts & only) | MySideBits(config), DangleStrengths(config), now, runs, config.DangleStyle, cutscene);
        }
        if(runs.Count > 0) {
            List<nint>? gone = null;
            foreach(var (who, run) in runs) if(now - run.Seen > 2.0) (gone ??= new()).Add(who);
            if(gone != null) foreach(var who in gone) runs.Remove(who);
        }
    }

    private const int DangleNpcMost = 12, DangleCutsceneMost = 40;
    private readonly List<(nint Address, float Far)> dangleNpcs = new();

    /// <summary>The NPCs (people - a monster's bones aren't found, it's left be) within the loose limbs' reach of the camera,
    /// nearest first, a few at most: event and battle NPCs, and every actor in a cutscene that isn't you or a pair. In a
    /// cutscene: everyone in it, however far.</summary>
    private unsafe List<(nint Address, float Far)> DangleNpcsNear(bool cutscene) {
        dangleNpcs.Clear();
        if(!CameraPosition(out var camera)) return dangleNpcs;
        var self = SelfActor()?.Address ?? 0;
        foreach(var obj in Objects) {
            if(obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter || obj.Address == 0 || obj.Address == self) continue;
            var kind = obj.ObjectKind;
            var cutsceneActor = obj.ObjectIndex >= 200;
            if(!cutsceneActor && !IsHumanizedPet(obj.Address) && kind is not (Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc or Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc)) continue;
            if((Client.IsGPosing && cutsceneActor) || others.IsActor(obj.Address)) continue;   // (GPose's own copies: as you've posed them - an actor of your own, the same)
            var far = Vector3.Distance(camera, obj.Position);
            if(far >= others.LooseWithin && !cutscene) continue;
            var isPair = false;
            foreach(var remote in remotes.Values) if(remote.Owner == obj.Address) { isPair = true; break; }
            if(isPair) continue;
            dangleNpcs.Add((obj.Address, far));
        }
        dangleNpcs.Sort((a, b) => a.Far.CompareTo(b.Far));
        var most = cutscene ? DangleCutsceneMost : DangleNpcMost;
        if(dangleNpcs.Count > most) dangleNpcs.RemoveRange(most, dangleNpcs.Count - most);
        return dangleNpcs;
    }

    private unsafe void DangleOne(nint actor, int mask, float[] strengths, double now, Dictionary<nint, LooseRun> looseRuns, int styleAt, bool anyDistance = false) {
        var style = LooseStyleOf(styleAt);
        // (no penis on a Lalafell; and not while it's a DPS giver's - the DPS has it then)
        if(DrawnLalafell(actor) || SelfLalafell) mask &= ~LoosePenis;
        else if((mask & LoosePenis) != 0) {
            if(scene.Dps.Gives(actor)) mask &= ~LoosePenis;
            // (a hand stroking it - a pair's on their own, say, a DPS not known here: it's the stroke's then too)
            if(PenisZone >= 0 && others.Stroking(actor, PenisZone) == true) mask &= ~LoosePenis;
            // (being lined up: the shaft as the animation has it)
            if(lineUps.Has(actor)) mask &= ~LoosePenis;
        }
        // (a hand on it - yours or a pair's: it stays just as it hung, still, and the grab moves it from there; let go: it swings on)
        var penisHeld = (mask & LoosePenis) != 0 && PenisZone >= 0 && others.Stroking(actor, PenisZone) != null;
        if((mask & LooseAll) == 0) { looseRuns.Remove(actor); return; }
        // (carried, or carrying: the carry's own swinging has them)
        if(others.Carried(actor)) { looseRuns.Remove(actor); return; }
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
        // (far from the camera: as the animation has them, like a carried one's)
        if(!anyDistance && CameraPosition(out var camera) && Vector3.Distance(camera, rootAt) >= others.LooseWithin) { looseRuns.Remove(actor); return; }
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        if(count <= 0 || count > 4096) return;
        if(!looseRuns.TryGetValue(actor, out var run)) {
            ByAddress.MakeRoom(looseRuns, 64, actor);
            looseRuns[actor] = run = new LooseRun { Body = new Body { Actor = actor } };
        }
        // (other parts, or a moment away: everything hangs still to begin with)
        if(run.Mask != mask || now - run.Seen > 0.5) { run.Mask = mask; Array.Clear(run.Parts); }
        run.Seen = now;
        var body = run.Body;
        var dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        var forward = Vector3.Transform(Vector3.UnitZ, rootTurn);

        // (a hand holding, grabbing, stroking: that hand and its fingers are the hold's - left as it has them)
        var handBusy = others.BusyHands(actor);
        bool Skip(in LooseSpec l) {
            var right = l.Bone.EndsWith("_r");
            // (one side only: the other as the animation has it)
            if((l.Part & LooseSided) != 0 && (right || l.Bone.EndsWith("_l")) && (mask & (l.Part << (right ? 21 : 16))) != 0) return true;
            return (l.Part & (LooseHands | LooseFingers)) != 0 && handBusy[right ? 1 : 0];
        }

        // every bone that may move, as the game has it this frame (or put back, if it didn't pose it again since)
        looseTree.Clear();
        foreach(var l in LooseSpecs) {
            if((mask & l.Part) == 0 || Skip(l)) continue;
            var b = BoneIndex(body, pose, l.Bone);
            if(b < 0 || b >= count) continue;
            foreach(var i in Subtree(body, pose, b)) if(i < count) looseTree.Add(i);
        }
        if(looseTree.Count == 0) return;
        looseStarts.Clear();
        foreach(var i in looseTree) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            var start = StartOf(body, i, *bone);
            looseStarts[i] = start;
            *bone = start;
        }

        looseTouched.Clear();
        for(var k = 0; k < LooseSpecs.Length; k++) {
            var l = LooseSpecs[k];
            if((mask & l.Part) == 0 || Skip(l)) continue;
            int b = BoneIndex(body, pose, l.Bone), t = BoneIndex(body, pose, l.Tip);
            var t2 = l.Tip2.Length > 0 ? BoneIndex(body, pose, l.Tip2) : -1;
            if(b < 0 || t < 0 || b >= count || t >= count || t2 >= count) continue;
            var pivotBone = BoneAt(pose, b, hkaPose.PropagateOrNot.DontPropagate);
            var tipBone = BoneAt(pose, t, hkaPose.PropagateOrNot.DontPropagate);
            if(pivotBone == null || tipBone == null) continue;
            var pivot = ToVector(pivotBone->Translation);
            var tip = ToVector(tipBone->Translation);
            if(t2 >= 0 && BoneAt(pose, t2, hkaPose.PropagateOrNot.DontPropagate) is var tip2Bone && tip2Bone != null) tip = (tip + ToVector(tip2Bone->Translation)) * 0.5f;
            var posed = tip - pivot;
            var pivotWorld = rootAt + Vector3.Transform(pivot * rootScale, rootTurn);
            var goalWorld = rootAt + Vector3.Transform(tip * rootScale, rootTurn);
            var length = Vector3.Distance(pivotWorld, goalWorld);
            if(!(length > 0.004f) || !float.IsFinite(length)) continue;
            var slot = System.Numerics.BitOperations.TrailingZeroCount(l.Part);
            var strength = slot < strengths.Length ? Math.Clamp(strengths[slot], 0f, 2f) : 1f;
            var shortOne = l.Part == LoosePenis || l.Short;
            var hangs = shortOne
                ? LimpStepShort(ref run.Parts[k], pivotWorld, goalWorld, length, rootAt, rootTurn, strength, dt, style, l.Part == LoosePenis && penisHeld, l.Slump > 0f ? MathF.Min(l.Most * 0.6f, 30f) * MathF.PI / 180f : 0f)
                : LimpStep(ref run.Parts[k], l, pivotWorld, goalWorld, length, forward, strength, dt, style);
            var swung = Vector3.Transform(hangs - pivotWorld, Quaternion.Inverse(rootTurn));
            if(swung.LengthSquared() < 1e-8f || posed.LengthSquared() < 1e-8f) continue;
            if(l.Hinge.Length > 0 && KneeHinge(body, pose, l.Hinge, count, pivot, posed, swung) is { } bent) {
                // (the knee kept to its hinge: the weight put there, what it had going the wrong way gone)
                swung = bent;
                ref var knee = ref run.Parts[k];
                var kept = pivotWorld + Vector3.Transform(Vector3.Normalize(bent), rootTurn) * length;
                if(Vector3.DistanceSquared(kept, knee.At) > 1e-8f) {
                    knee.Speed = (kept - knee.At) / dt * 0.2f + knee.Speed * 0.5f;
                    knee.At = kept;
                }
            }
            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(posed), Vector3.Normalize(swung)), -1f, 1f));
            if(!(angle > 0.002f) || !float.IsFinite(angle)) continue;
            var most = MathF.Min(l.Most * style.Reach * (1f + MathF.Max(strength - 1f, 0f) * 0.5f), 180f) * MathF.PI / 180;
            var swing = Quaternion.Slerp(Quaternion.Identity, FromTo(posed, swung), MathF.Min(1f, most / angle));
            if(angle > most) {
                // (as far as the joint goes: the weight stopped there, what it had going that way gone)
                ref var part = ref run.Parts[k];
                var held = pivotWorld + Vector3.Transform(Vector3.Transform(Vector3.Normalize(posed), swing), rootTurn) * length;
                if(shortOne) {
                    // (worked out on the body: there too - stopped against its reach, not bouncing off it)
                    var heldHere = Vector3.Transform(held - rootAt, Quaternion.Inverse(rootTurn));
                    part.Speed = (heldHere - part.At) / dt * 0.2f + part.Speed * 0.3f;
                    part.At = heldHere;
                } else {
                    part.Speed = (held - part.At) / dt * 0.2f + part.Speed * 0.5f;
                    part.At = held;
                }
            }
            if(!float.IsFinite(swing.W) || !float.IsFinite(swing.X)) continue;
            RotateSubtree(body, pose, b, pivot, Quaternion.Normalize(swing), looseTouched);
            // (a joint the game's animations show the reach of: kept inside it - the weight put where it stopped)
            var limited = LooseLimits.TryGetValue(l.Bone, out var limit) && LimitJoint(body, pose, b, count, pivot, limit, looseTouched);
            if(LoggingOn && (l.Part & (LooseHead | LooseTorso)) != 0 && actor == (SelfActor()?.Address ?? 0))
                LooseTrace(k, l, angle, most, limited, run.Parts[k].Speed.Length(), strength, style.Name, now);
            if(limited) {
                var tipNow = BoneAt(pose, t, hkaPose.PropagateOrNot.DontPropagate);
                if(tipNow != null && t2 < 0) {
                    ref var part = ref run.Parts[k];
                    var endWorld = rootAt + Vector3.Transform(ToVector(tipNow->Translation) * rootScale, rootTurn);
                    var end = shortOne ? Vector3.Transform(endWorld - rootAt, Quaternion.Inverse(rootTurn)) : endWorld;
                    // (a back / head held back by its reach: stopped there - the jump back to it not turned into a swing)
                    part.Speed = l.Slump > 0f ? part.Speed * 0.3f : (end - part.At) / dt * 0.2f + part.Speed * 0.3f;
                    part.At = end;
                }
            }
        }

        foreach(var i in looseTree) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            body.Last[i] = new Written { Valid = true, Base = looseStarts[i], Result = *bone };
        }
        // (the face's, the hair's, a hat's skeleton: along with the bone each hangs on)
        if(looseTouched.Count > 0) MoveHungSkeletons(actor, pose, looseStarts);
    }

    // (logging the head and the back: what each frame does to them - a jump called out the frame it happens)
    private readonly Dictionary<int, (float Angle, double At, double SaidAt)> looseTraces = new();
    private void LooseTrace(int k, in LooseSpec l, float angle, float most, bool limited, float speed, float strength, string style, double now) {
        var applied = MathF.Min(angle, most) * 180f / MathF.PI;
        looseTraces.TryGetValue(k, out var was);
        var jump = was.At > 0 && now - was.At < 0.2 ? MathF.Abs(applied - was.Angle) : 0f;
        var say = jump > 12f || now - was.SaidAt > 1.0;
        if(say) Log.Trace("loose", $"{l.Bone}{(jump > 12f ? $" JUMPED {jump:0} deg in a frame" : "")}: off the animation {angle * 180f / MathF.PI:0} deg (most {most * 180f / MathF.PI:0}, used {applied:0}), " +
            $"{(limited ? "held back by its joint's reach" : "inside its reach")}, swinging {speed:0.00} m/s, strength {strength:0.00}, slump {l.Slump:0}, style {style}");
        looseTraces[k] = (applied, now, say ? now : was.SaidAt);
    }
}

internal static class DangleJoints {
    /// <summary>A bone kept inside the reach the game's animations give it: its turn off its rest pose against its parent,
    /// about the rest axes - each clamped to what was seen, 5 degrees spare (none on an axis it never turns about - a hinge
    /// stays one). Turned back, with all that hangs on it, if it was out. True: it was.</summary>
    internal static unsafe bool LimitJoint(Body body, hkaPose* pose, int b, int count, Vector3 pivot, (Vector3 Min, Vector3 Max) limit, HashSet<int> touched) {
        var skeleton = pose->Skeleton;
        if(b >= skeleton->ReferencePose.Length || b >= skeleton->ParentIndices.Length) return false;
        int parent = skeleton->ParentIndices[b];
        if(parent < 0 || parent >= count) return false;
        var bone = BoneAt(pose, b, hkaPose.PropagateOrNot.DontPropagate);
        var up = BoneAt(pose, parent, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null || up == null) return false;
        var turn = Quaternion.Normalize(new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
        var upTurn = Quaternion.Normalize(new Quaternion(up->Rotation.X, up->Rotation.Y, up->Rotation.Z, up->Rotation.W));
        var r = skeleton->ReferencePose[b].Rotation;
        var rest = Quaternion.Normalize(new Quaternion(r.X, r.Y, r.Z, r.W));
        var off = Quaternion.Normalize(Quaternion.Inverse(rest) * Quaternion.Inverse(upTurn) * turn);
        if(off.W < 0) off = Quaternion.Negate(off);
        var angle = 2f * MathF.Acos(Math.Clamp(off.W, -1f, 1f));
        var sin = MathF.Sqrt(MathF.Max(1f - off.W * off.W, 0f));
        var vec = sin > 1e-6f ? new Vector3(off.X, off.Y, off.Z) / sin * angle * (180f / MathF.PI) : Vector3.Zero;
        if(!float.IsFinite(vec.X + vec.Y + vec.Z)) return false;
        static float Spare(float edge, bool low, float other) => MathF.Abs(edge) < 0.5f && MathF.Abs(other) < 0.5f ? 0f : low ? edge - 5f : edge + 5f;
        var lo = new Vector3(Spare(limit.Min.X, true, limit.Max.X), Spare(limit.Min.Y, true, limit.Max.Y), Spare(limit.Min.Z, true, limit.Max.Z));
        var hi = new Vector3(Spare(limit.Max.X, false, limit.Min.X), Spare(limit.Max.Y, false, limit.Min.Y), Spare(limit.Max.Z, false, limit.Min.Z));
        var kept = Vector3.Clamp(vec, lo, hi);
        if(Vector3.DistanceSquared(kept, vec) < 0.01f) return false;
        var keptAngle = kept.Length() * MathF.PI / 180f;
        var keptOff = keptAngle > 1e-6f ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(kept), keptAngle) : Quaternion.Identity;
        var want = Quaternion.Normalize(upTurn * rest * keptOff);
        var fix = Quaternion.Normalize(want * Quaternion.Inverse(turn));
        if(!float.IsFinite(fix.W + fix.X)) return false;
        RotateSubtree(body, pose, b, pivot, fix, touched);
        return true;
    }

    /// <summary>A knee's shin, kept to how a knee bends: in the plane the thigh and the bend make, from straight to well
    /// bent - never bent backwards past straight, barely to the side. The way it bends: the animation's own bend (or, the
    /// leg straight there, the foot going behind the body). Model space; null - nothing to go by.</summary>
    internal static unsafe Vector3? KneeHinge(Body body, hkaPose* pose, string hipName, int count, Vector3 knee, Vector3 posedShin, Vector3 swung) {
        var h = BoneIndex(body, pose, hipName);
        if(h < 0 || h >= count) return null;
        var hipBone = BoneAt(pose, h, hkaPose.PropagateOrNot.DontPropagate);
        if(hipBone == null) return null;
        var thigh = knee - ToVector(hipBone->Translation);
        if(thigh.LengthSquared() < 1e-8f || swung.LengthSquared() < 1e-10f) return null;
        thigh = Vector3.Normalize(thigh);
        // (the bend's way: the shin's part across the thigh - the animation's, if it bends there enough to tell)
        var across = posedShin - thigh * Vector3.Dot(posedShin, thigh);
        Vector3 back;
        if(posedShin.LengthSquared() > 1e-10f && across.Length() > posedShin.Length() * 0.05f) back = Vector3.Normalize(across);
        else {
            var behind = new Vector3(0f, -0.3f, -1f);
            behind -= thigh * Vector3.Dot(behind, thigh);
            if(behind.LengthSquared() < 1e-6f) return null;
            back = Vector3.Normalize(behind);
        }
        var side = Vector3.Normalize(Vector3.Cross(thigh, back));
        var dir = Vector3.Normalize(swung);
        // (how bent: 0 straight on from the thigh, up to 150 degrees - a hair past straight at most)
        var bend = MathF.Atan2(Vector3.Dot(dir, back), Vector3.Dot(dir, thigh));
        bend = Math.Clamp(bend, -3f * MathF.PI / 180, 150f * MathF.PI / 180);
        var sideways = Math.Clamp(Vector3.Dot(dir, side), -0.12f, 0.12f);
        var inPlane = thigh * MathF.Cos(bend) + back * MathF.Sin(bend);
        var kept = Vector3.Normalize(inPlane * MathF.Sqrt(1f - sideways * sideways) + side * sideways);
        return float.IsFinite(kept.X) ? kept * swung.Length() : null;
    }
}

internal sealed class DangleWindow(Plugin plugin, Func<Settings> settings)
    : ZoomWindow("Loose Limbs###GrabbySlappyDangle", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
    /// <summary>The loose parts, each ticked or not with how limp - in their window, and in the DPS one. Changed: true.</summary>
    internal static bool DrawDangleParts(Settings config, float column = 90f) {
        var changed = false;
        // (the way they move: Default, or one of the others to try)
        {
            var styles = DangleStyles;
            var at = Math.Clamp(config.DangleStyle, 0, styles.Length - 1);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Style");
            ImGui.SameLine(column * UiScale);
            ImGui.SetNextItemWidth(160 * UiScale);
            if(ImGui.BeginCombo("##danglestyle", styles[at].Name)) {
                for(var i = 0; i < styles.Length; i++) {
                    if(ImGui.Selectable(styles[i].Name + "##danglestyle" + i, i == at)) { config.DangleStyle = i; changed = true; }
                    if(ImGui.IsItemHovered()) PluginTip.Text(styles[i].Tip);
                }
                ImGui.EndCombo();
            }
            changed |= ResetIcon(config, nameof(Settings.DangleStyle));
            ImGui.Spacing();
        }
        changed |= Part("Head", LooseHead);
        changed |= Part("Torso", LooseTorso);
        changed |= Part("Hips", LooseHips);
        changed |= Part("Arms", LooseArms);
        changed |= Part("Hands", LooseHands);
        changed |= Part("Fingers", LooseFingers);
        changed |= Part("Legs", LooseLegs);
        changed |= Part("Feet", LooseFeet);
        changed |= Part("Tail", LooseTail);
        if(!SelfLalafell) changed |= Part("Penis", LoosePenis);
        return changed;

        bool Part(string label, int bit) {
            var scale = UiScale;
            var on = (config.DangleParts & bit) != 0;
            var slot = System.Numerics.BitOperations.TrailingZeroCount(bit);
            var strengths = DangleStrengths(config);
            var percent = strengths[slot] * 100f;
            var result = false;
            if(UiToggle(label + "##dangle", ref on)) {
                config.DangleParts = on ? config.DangleParts | bit : config.DangleParts & ~bit;
                result = true;
            }
            ImGui.SameLine(column * scale);
            ImGui.SetNextItemWidth(160 * scale);
            if(ImGui.SliderFloat("##dangles" + label, ref percent, 0f, 200f, "%.0f%%")) {
                strengths[slot] = Math.Clamp(percent / 100f, 0f, 2f);
                result = true;
            }
            result |= ResetIcon(config, $"{nameof(Settings.DangleStrength)}[{slot}]");
            // (two of them: the left, the right, or both)
            if((bit & LooseSided) != 0) {
                var noLeft = (config.DangleNoLeft & bit) != 0;
                var noRight = (config.DangleNoRight & bit) != 0;
                // (each lit: that side goes loose - both lit: both; one put out: that one stays as it is)
                var pad = ImGui.GetStyle().FramePadding;
                ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(0, pad.Y));
                ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(0.5f, 0.5f));
                for(var k = 0; k < 2; k++) {
                    ImGui.SameLine(0, k == 0 ? 6 * scale : 2 * scale);
                    var lit = k == 0 ? !noLeft : !noRight;
                    if(lit) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
                    if(ImGui.Button($"{(k == 0 ? "L" : "R")}##dangleside{label}{k}", new Vector2(ImGui.GetFrameHeight(), 0))) {
                        if(k == 0) config.DangleNoLeft ^= bit; else config.DangleNoRight ^= bit;
                        result = true;
                    }
                    if(lit) ImGui.PopStyleColor();
                    if(ImGui.IsItemHovered()) PluginTip.Text($"{(k == 0 ? "Left" : "Right")} {label.ToLowerInvariant()}: {(lit ? "loose" : "left as it is")}");
                }
                ImGui.PopStyleVar(2);
            }
            return result;
        }
    }

    protected override void DrawBody() {
        var config = settings();
        var changed = UiToggle("Perma Dangle##permadangle", ref config.PermaDangle);
        if(ImGui.IsItemHovered()) PluginTip.Text("Your loose limbs stay on: STOP ALL and /slappy stop leave them be.");
        ImGui.Separator();
        changed |= DrawDangleParts(config);
        ImGui.Spacing();
        changed |= UiToggle("Enable for NPCs (Cutscenes too)##danglenpcs", ref config.DangleNpcs);
        if(ImGui.IsItemHovered()) PluginTip.Text("The same loose limbs on the NPCs close to the camera - in a cutscene, everyone in it. Only on your screen.");
        if(changed) plugin.Save();
    }
}
