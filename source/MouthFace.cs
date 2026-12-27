using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// DPS into the mouth: the face goes with it - as a hand-made animation of it has it. The jaw drops a little as soon as
// it's in and opens on the deeper it goes - the whole mouth with it, lips, corners, chin and tongue (a thick one: held
// wide open the whole time, stretched right round it), the cheeks draw in each time it pulls back, and deep down the
// throat swells (wider front to back than side to side) and eases back as it comes out. The face's bones on its own
// skeleton, the throat's on the body's - written over what the game has there each frame, gone once it's out. The one
// receiving's own settings decide (DPS settings, Bulge: "Mouth opens", "Throat").
internal sealed class OpenMouths(ActorSettings whose) {
    private sealed class MouthState {
        public float Want;           // (how open it wants to be, 0..1, as of the last bend)
        public float Open;           // (how open it is, eased)
        public float Hollow;         // (cheeks drawn in, eased)
        public float LastIn = -1f;   // (how far in, last bend - for the pulling back)
        public float Deep, Throat;   // (how far in against all the way, 0..1 - and the throat's swell, eased)
        public float Girth = 1f;     // (how thick it is, against a usual one)
        public float ThroatShown;    // (the throat's swell as shown, eased)
        public float Pull;           // (how fast it's pulling back, m/s, smoothed)
        public double Seen;          // (the last bend)
        public float Tongue, TongueShown;   // (the tongue out, licking - Oral.cs: how far, and as shown, eased)
        public float TonguePhase;    // (...where in its wave it is, radians: the lick's own)
    }
    private readonly Dictionary<nint, MouthState> states = ByAddress.Map<MouthState>();

    private const float Full = 0.05f;   // (m in for the jaw to be open all the way)

    /// <summary>(From the shaft's bend, the mouth:) how far in it is now.</summary>
    internal void Note(nint on, float inside, float weight, float girth = 1f) {
        if(!float.IsFinite(inside)) return;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        var m = Of(on);
        inside = MathF.Max(inside, 0f);
        var w = Math.Clamp(weight, 0f, 1f);
        // (open a little as soon as it's in - more the deeper; thick: wide open the whole time)
        var deep = Math.Clamp(inside / Full, 0f, 1f);
        var thick = ThickOf(girth);
        m.Want = (inside > 0.003f ? MathF.Max(0.75f + 0.25f * deep, thick) * Math.Clamp(inside / 0.015f, 0f, 1f) : 0f) * w;
        m.Deep = deep * w;
        m.Girth += (girth - m.Girth) * 0.2f;
        // (the throat: once it's in past the mouth - about as far again as the mouth's full)
        // (from as deep as the one with it in their mouth has the throat start, to as deep as it's all the way)
        var (throatFrom, throatTo) = ThroatDepthsFor(on);
        m.Throat = Math.Clamp((inside - throatFrom) / MathF.Max(throatTo - throatFrom, 0.01f), 0f, 1f) * w;
        if(m.LastIn >= 0f) {
            var pull = (m.LastIn - inside) / dt;   // (+: coming out)
            m.Pull += (pull - m.Pull) * (1 - MathF.Exp(-dt * 12f));
        }
        m.LastIn = inside;
        m.Tongue = 0f;   // (a shaft in it: no tongue out)
        m.Seen = clock.Elapsed.TotalSeconds;
    }

    /// <summary>(From a lick) the mouth ajar, the tongue out (or not) and waved, <paramref name="weight"/> of the way (0..1).</summary>
    internal void Lick(nint on, float weight, bool tongue, float phase) {
        var m = Of(on);
        m.Want = 0.4f * weight;   // (the lips about 2.4 cm apart, as a lick animation has them)
        m.Deep = 0f;
        m.Throat = 0f;
        m.Tongue = (tongue ? 1f : 0f) * weight;
        m.TonguePhase = phase;
        m.Pull = 0f;      // (nothing pulled out of it: no cheeks drawn in from a shaft before)
        m.Girth = 0f;     // (...nor its lips' ring left as wide as a thick one had it)
        m.LastIn = -1f;
        m.Seen = clock.Elapsed.TotalSeconds;
    }

    private MouthState Of(nint on) {
        if(states.TryGetValue(on, out var m)) return m;
        ByAddress.MakeRoom(states, 16, on);
        return states[on] = new MouthState();
    }

    /// <summary>How far in something is (m). Null: nothing is, or it's not known.</summary>
    internal float? Inside(nint on) => states.TryGetValue(on, out var m) && m.LastIn >= 0 ? m.LastIn : null;

    /// <summary>Something shows in the throat.</summary>
    internal bool ThroatBusy(nint who) => states.TryGetValue(who, out var m) && m.ThroatShown > .01f;

    /// <summary>How it is, for the log. Null: nothing's been in it lately.</summary>
    internal (float Open, float Wants, float In)? Now(nint who) => states.TryGetValue(who, out var m) ? (m.Open, m.Want, m.LastIn) : null;

    private bool OpensFor(nint actor) => whose.Mine(actor) ? whose.Yours().MouthOpens : whose.StyleOf(actor)?.Mouth.MouthOpens ?? (!whose.SentNone(actor) && whose.Yours().MouthOpens);
    private float ThroatFor(nint actor) {
        if(whose.Mine(actor)) return Yours();
        return whose.StyleOf(actor) is { Mouth.Throat: { } theirs } ? theirs : !whose.SentNone(actor) ? Yours() : 0f;
        float Yours() => whose.Yours() is { ThroatOn: true } set ? Math.Clamp(set.ThroatStrength, 0f, 3f) : 0f;
    }

    internal const float ThroatDeepest = 0.4f;

    /// <summary>How deep the throat starts, and how deep it's all the way (m).</summary>
    internal (float From, float To) ThroatDepthsFor(nint actor) {
        var yours = whose.Yours();
        var (from, to) = (whose.Mine(actor) ? null : whose.StyleOf(actor)?.Mouth.ThroatDepth) ?? (yours.ThroatDepthFrom, yours.ThroatDepthTo);
        from = Math.Clamp(from, 0f, ThroatDeepest);
        return (from, MathF.Max(Math.Clamp(to, 0f, ThroatDeepest), from + 0.01f));
    }

    private float JawFor(nint actor) => (whose.Mine(actor) ? null : whose.StyleOf(actor)?.Mouth.MouthJaw) ?? whose.Yours().MouthJaw;

    /// <summary>(Render, after the shafts are bent.) Each mouth with something in it - or just out - posed.</summary>
    internal void Apply() {
        if(states.Count == 0) return;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        var now = clock.Elapsed.TotalSeconds;
        List<nint>? gone = null;
        foreach(var (who, m) in states) {
            var fresh = now - m.Seen < 0.2;
            var want = fresh ? m.Want : 0f;
            m.Open += (want - m.Open) * (1 - MathF.Exp(-dt * (want > m.Open ? 9f : 5f)));
            var hollowWant = fresh && m.Want > 0.2f ? Math.Clamp(m.Pull / 0.25f, 0f, 1f) : 0f;
            var throatWant = fresh ? m.Throat : 0f;
            m.ThroatShown += (throatWant - m.ThroatShown) * (1 - MathF.Exp(-dt * (throatWant > m.ThroatShown ? 10f : 5f)));
            m.Hollow += (hollowWant - m.Hollow) * (1 - MathF.Exp(-dt * (hollowWant > m.Hollow ? 10f : 4f)));
            var tongueWant = fresh ? m.Tongue : 0f;
            m.TongueShown += (tongueWant - m.TongueShown) * (1 - MathF.Exp(-dt * (tongueWant > m.TongueShown ? 10f : 5f)));
            if(!fresh && m.Open < 0.003f && m.Hollow < 0.003f && m.ThroatShown < 0.003f && m.TongueShown < 0.003f) { (gone ??= new()).Add(who); continue; }
            if(!Presence.Has(who)) { (gone ??= new()).Add(who); continue; }
            try {
                var thick = ThickOf(m.Girth);
                // (the tongue out with the mouth's own face off: the jaw only ajar for it)
                var opens = OpensFor(who);
                var tongue = Math.Clamp(m.TongueShown, 0f, 1f);
                if((opens || tongue > 0.003f) && !FarFromCamera(who))
                    PoseMouth(who, opens ? SmoothStep(Math.Clamp(m.Open, 0f, 1f)) : 0.3f * tongue, SmoothStep(Math.Clamp(m.Hollow, 0f, 1f)), thick, tongue, m.TonguePhase);
                if(ThroatFor(who) is > 0f and var strength) PoseThroat(who, SmoothStep(Math.Clamp(m.ThroatShown, 0f, 1f)) * strength * (1f + 0.5f * thick));
            } catch(Exception ex) { Log.Warning($"[mouth] {ex}"); }
        }
        if(gone != null) foreach(var who in gone) states.Remove(who);
    }

    // The mouth's shape, bone by bone (in the face's own directions: across to its left, up, out of the face - for a face
    // with its eyes 5 cm apart): where each bone goes and how it turns, opened round as wide as it goes - for the thickest.
    // A thinner one: the same shape, made smaller.
    internal static readonly (string Bone, Vector3 Move, Quaternion Turn, Vector3 Stretch, Vector3 Shear)[] MouthShape = {
        ("j_f_ago", new(0.0000f, -0.0228f, 0.0030f), new(0.1583f, 0.0000f, 0.0000f, 0.9874f), new(0.0000f, 0.0000f, 0.0000f), new(0.0000f, 0.0000f, -0.0000f)),
        ("j_f_bero_01", new(0.0000f, -0.0205f, -0.0070f), new(0.2554f, 0.0000f, 0.0000f, 0.9668f), new(-0.1154f, -0.0995f, 0.2619f), new(0.0000f, 0.0000f, -0.0774f)),
        ("j_f_bero_02", new(0.0000f, -0.0289f, -0.0025f), new(0.1573f, 0.0000f, 0.0000f, 0.9876f), new(-0.2131f, -0.1332f, 0.5351f), new(0.0000f, 0.0000f, -0.2446f)),
        ("j_f_bero_03", new(0.0000f, -0.0362f, 0.0053f), new(0.3001f, 0.0000f, 0.0000f, 0.9539f), new(-0.0396f, 0.0220f, 0.0223f), new(0.0000f, 0.0000f, -0.0586f)),
        ("j_f_dago", new(0.0000f, -0.0223f, -0.0001f), new(0.1583f, 0.0000f, 0.0000f, 0.9874f), new(0.0000f, 0.0000f, 0.0000f), new(0.0000f, 0.0000f, -0.0000f)),
        ("j_f_dhoho_l", new(0.0279f, 0.0000f, 0.0000f), new(-0.0336f, -0.3059f, 0.2888f, 0.9066f), new(0.0260f, 0.1430f, -0.1308f), new(-0.1370f, -0.0443f, -0.0229f)),
        ("j_f_dhoho_r", new(-0.0279f, 0.0000f, 0.0000f), new(-0.0336f, 0.3059f, -0.2888f, 0.9066f), new(0.0260f, 0.1430f, -0.1308f), new(0.1370f, 0.0443f, -0.0229f)),
        ("j_f_dlip_01_l", new(0.0035f, -0.0502f, -0.0180f), new(0.1907f, -0.2882f, 0.0069f, 0.9384f), new(0.2570f, -0.1323f, -0.0076f), new(0.0068f, 0.2764f, -0.1119f)),
        ("j_f_dlip_01_r", new(-0.0035f, -0.0502f, -0.0180f), new(0.1907f, 0.2882f, -0.0069f, 0.9384f), new(0.2570f, -0.1323f, -0.0076f), new(-0.0068f, -0.2764f, -0.1119f)),
        ("j_f_dlip_02_l", new(0.0035f, -0.0517f, -0.0161f), new(0.2679f, -0.2672f, 0.0000f, 0.9257f), new(0.2360f, -0.0420f, -0.0853f), new(0.0168f, 0.2384f, -0.1485f)),
        ("j_f_dlip_02_r", new(-0.0035f, -0.0517f, -0.0161f), new(0.2679f, 0.2672f, -0.0000f, 0.9257f), new(0.2360f, -0.0420f, -0.0853f), new(-0.0168f, -0.2384f, -0.1485f)),
        ("j_f_dmlip_01_l", new(0.0092f, -0.0422f, -0.0138f), new(-0.0478f, -0.0420f, 0.1790f, 0.9818f), new(0.0574f, 0.1505f, -0.1426f), new(0.0319f, -0.1886f, 0.0295f)),
        ("j_f_dmlip_01_r", new(-0.0092f, -0.0422f, -0.0138f), new(-0.0478f, 0.0420f, -0.1790f, 0.9818f), new(0.0574f, 0.1505f, -0.1426f), new(-0.0319f, 0.1886f, 0.0295f)),
        ("j_f_dmlip_02_l", new(0.0092f, -0.0433f, -0.0121f), new(0.0918f, 0.0409f, 0.4311f, 0.8967f), new(-0.1463f, 0.6080f, -0.0697f), new(0.3635f, -0.0601f, -0.4431f)),
        ("j_f_dmlip_02_r", new(-0.0092f, -0.0433f, -0.0121f), new(0.0918f, -0.0409f, -0.4311f, 0.8967f), new(-0.1463f, 0.6080f, -0.0697f), new(-0.3635f, 0.0601f, -0.4431f)),
        ("j_f_dslip_l", new(0.0154f, -0.0300f, -0.0051f), new(-0.1046f, 0.0516f, 0.4752f, 0.8721f), new(-0.1129f, 0.7660f, 0.2805f), new(0.6139f, 0.4245f, 0.8572f)),
        ("j_f_dslip_r", new(-0.0154f, -0.0300f, -0.0051f), new(-0.1046f, -0.0516f, -0.4752f, 0.8721f), new(-0.1129f, 0.7660f, 0.2805f), new(-0.6139f, -0.4245f, 0.8572f)),
        ("j_f_hagukidn", new(0.0000f, -0.0397f, -0.0113f), new(0.1583f, 0.0000f, 0.0000f, 0.9874f), new(0.0000f, 0.0000f, 0.0000f), new(0.0000f, 0.0000f, -0.0000f)),
        ("j_f_hagukiup", new(0.0000f, 0.0093f, 0.0004f), new(0.0000f, 0.0000f, 0.0000f, 1.0000f), new(-0.0000f, -0.0000f, -0.0000f), new(0.0000f, 0.0000f, 0.0000f)),
        ("j_f_shoho_l", new(0.0163f, -0.0120f, 0.0042f), new(-0.0425f, 0.1657f, 0.2685f, 0.9480f), new(-0.0937f, 0.2719f, -0.1048f), new(-0.1625f, -0.0495f, 0.0848f)),
        ("j_f_shoho_r", new(-0.0163f, -0.0120f, 0.0042f), new(-0.0425f, -0.1657f, -0.2685f, 0.9480f), new(-0.0937f, 0.2719f, -0.1048f), new(0.1625f, 0.0495f, 0.0848f)),
        ("j_f_ulip_01_l", new(0.0035f, 0.0071f, 0.0113f), new(-0.0646f, -0.1109f, -0.0378f, 0.9910f), new(0.3717f, -0.1817f, -0.0984f), new(-0.0339f, 0.1147f, -0.0101f)),
        ("j_f_ulip_01_r", new(-0.0035f, 0.0071f, 0.0113f), new(-0.0646f, 0.1109f, 0.0378f, 0.9910f), new(0.3717f, -0.1817f, -0.0984f), new(0.0339f, -0.1147f, -0.0101f)),
        ("j_f_ulip_02_l", new(0.0035f, 0.0071f, 0.0113f), new(-0.0926f, -0.1027f, -0.0409f, 0.9895f), new(0.4453f, -0.2212f, -0.0995f), new(-0.0426f, 0.1237f, -0.0073f)),
        ("j_f_ulip_02_r", new(-0.0035f, 0.0071f, 0.0113f), new(-0.0926f, 0.1027f, 0.0409f, 0.9895f), new(0.4453f, -0.2212f, -0.0995f), new(0.0426f, -0.1237f, -0.0073f)),
        ("j_f_umlip_01_l", new(0.0096f, 0.0038f, 0.0076f), new(-0.1100f, -0.1516f, 0.0575f, 0.9806f), new(0.0762f, 0.0560f, -0.1177f), new(-0.0023f, -0.0468f, -0.0180f)),
        ("j_f_umlip_01_r", new(-0.0096f, 0.0038f, 0.0076f), new(-0.1100f, 0.1516f, -0.0575f, 0.9806f), new(0.0762f, 0.0560f, -0.1177f), new(0.0023f, 0.0468f, -0.0180f)),
        ("j_f_umlip_02_l", new(0.0096f, 0.0038f, 0.0074f), new(-0.1618f, -0.2410f, -0.0299f, 0.9565f), new(0.3614f, -0.2170f, -0.0572f), new(-0.0648f, -0.0055f, 0.0262f)),
        ("j_f_umlip_02_r", new(-0.0096f, 0.0038f, 0.0074f), new(-0.1618f, 0.2410f, 0.0299f, 0.9565f), new(0.3614f, -0.2170f, -0.0572f), new(0.0648f, 0.0055f, 0.0262f)),
        ("j_f_uslip_l", new(0.0159f, -0.0020f, 0.0029f), new(0.0555f, 0.2757f, -0.5263f, 0.8024f), new(-0.0230f, 1.1333f, -0.0821f), new(-0.9338f, 0.2919f, -0.3628f)),
        ("j_f_uslip_r", new(-0.0159f, -0.0020f, 0.0029f), new(0.0555f, -0.2757f, 0.5263f, 0.8024f), new(-0.0230f, 1.1333f, -0.0821f), new(0.9338f, -0.2919f, -0.3628f)),
    };

    // The tongue out, licking: each of its bones moved this far (m, the shape's left / up / out) - all the way out: the
    // whole tongue slid out together, as a lick animation has it (up a little: the shape, ajar for a lick, has it lower).
    private static readonly (string Bone, Vector3 By)[] TongueOut = {
        ("j_f_bero_01", new(0f, 0.0045f, 0.027f)),
        ("j_f_bero_02", new(0f, 0.0042f, 0.0265f)),
        ("j_f_bero_03", new(0f, 0.0042f, 0.0265f)),
    };
    // (licking: the tongue's middle and tip turned down from the face this far, degrees - waved this far either way with
    // each lick, the tip that far behind the middle; as a lick animation has them)
    private const float TongueDown = 19f, TongueWaveMid = 13f, TongueWaveTip = 22f, TongueTipLag = 35f;

    /// <summary>The throat swelled (the neck bone widened across - more front to back than side to side, as the animation
    /// has it), the skin there pushed out round what's in it.</summary>
    private static unsafe void PoseThroat(nint actor, float swell) {
        if(swell < 0.002f) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(actor);
        int neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao");
        if(neck < 0 || !PosedBones.PutBack(pose, neck, out var s)) return;
        // (its own axes: the one along the neck left; of the other two, the one facing forward swells the more)
        var turn = Quaternion.Normalize(new Quaternion(s.Rotation.X, s.Rotation.Y, s.Rotation.Z, s.Rotation.W));
        var back = Quaternion.Inverse(turn);
        var along = head >= 0 ? SafeNormal(Vector3.Transform(ToVector(pose->ModelPose[head].Translation) - ToVector(s.Translation), back), Vector3.UnitX) : Vector3.UnitX;
        var forward = SafeNormal(Vector3.Transform(Vector3.UnitZ, back), Vector3.UnitZ);
        var a = new[] { MathF.Abs(along.X), MathF.Abs(along.Y), MathF.Abs(along.Z) };
        var length = a[0] >= a[1] && a[0] >= a[2] ? 0 : a[1] >= a[2] ? 1 : 2;
        var f = new[] { MathF.Abs(forward.X), MathF.Abs(forward.Y), MathF.Abs(forward.Z) };
        f[length] = -1;
        var front = f[0] >= f[1] && f[0] >= f[2] ? 0 : f[1] >= f[2] ? 1 : 2;
        var grow = new[] { 1f, 1f, 1f };
        for(var i = 0; i < 3; i++) if(i != length) grow[i] = 1f + swell * (i == front ? 0.54f : 0.35f);
        var r = s;
        r.Scale.X *= grow[0]; r.Scale.Y *= grow[1]; r.Scale.Z *= grow[2];
        PosedBones.Write(pose, neck, s, r);
    }

    private double ringLogAt;

    /// <summary>The middle of the mouth, opened as wide as it'll go round this one (model space) - where the shaft goes in.
    /// Only asked: nothing's posed.</summary>
    internal unsafe bool Middle(nint actor, out Vector3 middle) {
        middle = default;
        var pose = FacePose(actor);
        if(pose == null || RingOf(actor, pose, 1f, states.TryGetValue(actor, out var m) ? ThickOf(m.Girth) : 0f) is not { } ring) return false;
        middle = ring.Middle;
        return true;
    }

    // ---- where a mouth goes

    /// <summary>The lips' ring.</summary>
    /// <param name="Full">How far each bone goes against the shape.</param>
    /// <param name="Narrow">How much smaller than the shape round a thinner one.</param>
    /// <param name="Lips">...and the lips' own ring.</param>
    /// <param name="Centre">The lips' middle, opened as far as the shape.</param>
    /// <param name="Middle">...and as they are in the ring.</param>
    private readonly record struct Ring(FaceFitted Face, float Full, float Narrow, float Lips, Vector3 Centre, Vector3 Middle) {
        internal Vector3 At(Vector3 from, int k) => from + Face.Here(MouthShape[k].Move) * (Full * Face.Size);
    }

    private static float ThickOf(float girth) => Math.Clamp((girth - 1.2f) / 0.8f, 0f, 1f);
    private static bool IsLip(int k) => MouthShape[k].Bone.Contains("lip");

    private static unsafe int[] RowsOf(hkaPose* pose) {
        var rig = Skeletons.Of(pose);
        if(rig.MouthRows is { } rows) return rows;
        rows = new int[MouthShape.Length];
        for(var k = 0; k < rows.Length; k++) rows[k] = FaceBone(pose, MouthShape[k].Bone);
        return rig.MouthRows = rows;
    }

    /// <summary>The face as the shape has it: found from the face's bones that don't move with the mouth (eyes, nose, brows, the
    /// face's own) - where they are here against where they are on the face the shape was made on. Asked several times a
    /// frame: worked out again only when one of them has moved. Null: too few of them.</summary>
    private static unsafe FaceFitted? FitOf(hkaPose* pose) {
        using var lent = Spare.List(out List<(Vector3 Here, Vector3 There)> marks);
        foreach(var (name, there) in MouthMarks) if(PosedBones.Start(pose, FaceBone(pose, name), out var s)) marks.Add((ToVector(s.Translation), there));
        var rig = Skeletons.Of(pose);
        if(rig.MouthFit is { } had && System.Runtime.InteropServices.CollectionsMarshal.AsSpan(marks).SequenceEqual(had.Marks)) return had;
        return MouthFit(marks, out var turn, out var size, out var flipped) ? rig.MouthFit = new(marks.ToArray(), turn, size, flipped) : null;
    }

    private unsafe Ring? RingOf(nint actor, hkaPose* pose, float open, float thick) {
        if(FitOf(pose) is not { } face) return null;
        // (how far: as open as it is - by the receiving one's own "Jaw", 20 being the shape as made. How big: the shape as
        // made round the thickest; round a thinner one, the same ring of lips drawn in round its middle - still round)
        // (...the lips' ring drawn in only as far as it's open: shut, the lips as they are - not drawn in round nothing, a
        // fifth smaller the moment it starts and back the moment it ends)
        var narrow = 0.8f + 0.2f * thick;
        var ring = new Ring(face, open * Math.Clamp(JawFor(actor) / 20f, 0f, 2f), narrow, 1f + (narrow - 1f) * Math.Clamp(open, 0f, 1f), default, default);
        Vector3 centre = Vector3.Zero, closed = Vector3.Zero;
        var lips = 0;
        var rows = RowsOf(pose);
        for(var k = 0; k < rows.Length; k++) {
            if(!IsLip(k) || !PosedBones.Start(pose, rows[k], out var s)) continue;
            var from = ToVector(s.Translation);
            centre += ring.At(from, k); closed += from; lips++;
        }
        if(lips == 0) return null;
        centre /= lips; closed /= lips;
        // (a smaller ring: its middle only part of the way down from where the lips meet - the upper lip stays up)
        return ring with { Centre = centre, Middle = Vector3.Lerp(closed, centre, ring.Lips) };
    }

    /// <summary>The mouth posed; <paramref name="tongue"/>: how far the tongue's out (licking, 0..1); <paramref name="phase"/>: where in
    /// its wave it is (radians - NaN: not waved).</summary>
    private unsafe void PoseMouth(nint actor, float open, float hollow, float thick, float tongue, float phase) {
        var pose = FacePose(actor);
        if(pose == null) return;
        var parents = pose->Skeleton->ParentIndices;
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        var rows = RowsOf(pose);
        int cheekL = FaceBone(pose, "j_f_hoho_l"), cheekR = FaceBone(pose, "j_f_hoho_r");
        using var lent1 = Spare.Map(out Dictionary<int, int> row);
        for(var k = 0; k < rows.Length; k++) if(rows[k] >= 0 && rows[k] < count) row[rows[k]] = k;
        if(row.Count == 0) return;
        // (the rest that hangs on a moved bone goes with it)
        using var lentFollow = Spare.List(out List<(int Bone, int Lead)> follow);
        for(var i = 0; i < count; i++) {
            if(row.ContainsKey(i)) continue;
            for(var p = i < parents.Length ? parents[i] : -1; p >= 0 && p < parents.Length; p = parents[p])
                if(row.ContainsKey(p)) { follow.Add((i, p)); break; }
        }
        // the game's pose of it all first (our last frame's undone)
        using var lentStart = Spare.Map(out Dictionary<int, hkQsTransformf> start);
        void Take(int i) { if(i >= 0 && !start.ContainsKey(i) && PosedBones.PutBack(pose, i, out var s)) start[i] = s; }
        foreach(var i in row.Keys) Take(i);
        foreach(var (i, _) in follow) Take(i);
        Take(cheekL); Take(cheekR);

        if(RingOf(actor, pose, open, thick) is not { } ring) return;
        if(LoggingOn) {
            var rig = Skeletons.Of(pose);
            var outward = SafeNormal(ring.Face.Here(Vector3.UnitZ), Vector3.UnitZ);
            if(!rig.MouthLogged && (rig.MouthLogged = true)) Log.Trace("mouth", $"face: {ring.Face.Marks.Length} marks, size {ring.Face.Size:0.###}, left/right flipped {ring.Face.Flipped}, out {outward.X:0.##},{outward.Y:0.##},{outward.Z:0.##}");
            if(clock.Elapsed.TotalSeconds - ringLogAt > 1.0) {
                ringLogAt = clock.Elapsed.TotalSeconds;
                Log.Trace("mouth", $"open {open:0.##}, thick {thick:0.##}, ring {ring.Narrow:0.##}");
            }
        }
        using var lentResult = Spare.Map(out Dictionary<int, hkQsTransformf> result);
        Opened(ring, row, start, result, tongue, phase);
        // the cheeks: drawn in as it pulls back
        var drawnIn = SafeNormal(ring.Face.Here(Vector3.UnitX), Vector3.UnitX) * (0.006f * ring.Face.Size * hollow);
        Shift(cheekL, -drawnIn);
        Shift(cheekR, drawnIn);
        void Shift(int i, Vector3 by) {
            if(i < 0 || !start.TryGetValue(i, out var s)) return;
            var r = result.TryGetValue(i, out var had) ? had : s;
            r.Translation.X += by.X; r.Translation.Y += by.Y; r.Translation.Z += by.Z;
            result[i] = r;
        }
        foreach(var (i, r) in result) PosedBones.Write(pose, i, start[i], r);
        // (what hangs on them: carried along as they moved)
        foreach(var (i, lead) in follow) {
            if(!start.TryGetValue(i, out var s) || !start.TryGetValue(lead, out var ls) || !result.TryGetValue(lead, out var lr)) continue;
            var d = Quaternion.Normalize(new Quaternion(lr.Rotation.X, lr.Rotation.Y, lr.Rotation.Z, lr.Rotation.W)
                * Quaternion.Inverse(new Quaternion(ls.Rotation.X, ls.Rotation.Y, ls.Rotation.Z, ls.Rotation.W)));
            var at = ToVector(lr.Translation) + Vector3.Transform(ToVector(s.Translation) - ToVector(ls.Translation), d);
            var q = Quaternion.Normalize(d * new Quaternion(s.Rotation.X, s.Rotation.Y, s.Rotation.Z, s.Rotation.W));
            var r = s;
            r.Translation.X = at.X; r.Translation.Y = at.Y; r.Translation.Z = at.Z;
            r.Rotation.X = q.X; r.Rotation.Y = q.Y; r.Rotation.Z = q.Z; r.Rotation.W = q.W;
            PosedBones.Write(pose, i, s, r);
        }
    }

    /// <summary>Where each of the mouth's bones goes from where it starts.</summary>
    private static void Opened(in Ring ring, Dictionary<int, int> row, Dictionary<int, hkQsTransformf> start, Dictionary<int, hkQsTransformf> result, float tongue, float phase) {
        var (face, full, size) = (ring.Face, ring.Full, ring.Face.Size);
        var o = face.Turn;
        int tongueMid = -1, tongueTip = -1;   // (licking: the tongue's middle and tip, waved - and the middle's turn for it)
        var tongueMidTurn = Quaternion.Identity;
        foreach(var (i, k) in row) {
            if(!start.TryGetValue(i, out var s)) continue;
            var shape = MouthShape[k];
            var lip = IsLip(k);
            var from = ToVector(s.Translation);
            var p = ring.At(from, k);
            var to = lip ? ring.Middle + (p - ring.Centre) * ring.Lips : from + (p - from) * ring.Narrow;
            var by = to - from;
            var amount = lip ? full : full * ring.Narrow;
            var spin = MouthTurnHere(o, ScaleTurn(shape.Turn, amount));
            var q = Quaternion.Normalize(spin * new Quaternion(s.Rotation.X, s.Rotation.Y, s.Rotation.Z, s.Rotation.W));
            var r = s;
            r.Translation.X += by.X; r.Translation.Y += by.Y; r.Translation.Z += by.Z;
            r.Rotation.X = q.X; r.Rotation.Y = q.Y; r.Rotation.Z = q.Z; r.Rotation.W = q.W;
            // (stretched as the shape has it - less round a smaller ring: each of the bone's own axes as long as the
            // stretch makes it)
            var stretchBy = full * ring.Narrow;
            var st = shape.Stretch; var sh = shape.Shear;
            var d = new M3(st.X, sh.X, sh.Y, sh.X, st.Y, sh.Z, sh.Y, sh.Z, st.Z);
            var dm = M3Mul(M3Mul(o, d), M3T(o));
            float Along(Vector3 axis) {
                var g = Vector3.Transform(axis, q);
                var dg = new Vector3((float)(dm[0, 0] * g.X + dm[0, 1] * g.Y + dm[0, 2] * g.Z), (float)(dm[1, 0] * g.X + dm[1, 1] * g.Y + dm[1, 2] * g.Z), (float)(dm[2, 0] * g.X + dm[2, 1] * g.Y + dm[2, 2] * g.Z));
                return Math.Clamp((g + dg * stretchBy).Length(), 0.25f, 4f);
            }
            r.Scale.X = s.Scale.X * Along(Vector3.UnitX); r.Scale.Y = s.Scale.Y * Along(Vector3.UnitY); r.Scale.Z = s.Scale.Z * Along(Vector3.UnitZ);
            // (licking: the tongue out past the lips - in the shape's own directions, as big as this face)
            if(tongue > 0.001f) {
                foreach(var (tongueBone, tongueBy) in TongueOut)
                    if(tongueBone == shape.Bone) {
                        var push = face.Here(tongueBy) * (size * tongue);
                        if(float.IsFinite(push.X) && float.IsFinite(push.Y) && float.IsFinite(push.Z)) { r.Translation.X += push.X; r.Translation.Y += push.Y; r.Translation.Z += push.Z; }
                    }
                // (waved: turned down about the face's own left, as the shape turns it (a positive turn drops it with the
                // jaw) - all of it from the face, so less what the shape's own turn has done already)
                var down = !float.IsFinite(phase) ? float.NaN : shape.Bone == "j_f_bero_02" ? TongueDown + TongueWaveMid * MathF.Cos(phase) :
                    shape.Bone == "j_f_bero_03" ? TongueDown + TongueWaveTip * MathF.Cos(phase - TongueTipLag * MathF.PI / 180f) : float.NaN;
                if(float.IsFinite(down)) {
                    var own = 2f * MathF.Atan2(shape.Turn.X, shape.Turn.W) * amount;
                    var wave = MouthTurnHere(o, Quaternion.CreateFromAxisAngle(Vector3.UnitX, (down * MathF.PI / 180f - own) * tongue));
                    var bent = Quaternion.Normalize(wave * new Quaternion(r.Rotation.X, r.Rotation.Y, r.Rotation.Z, r.Rotation.W));
                    if(float.IsFinite(bent.W) && float.IsFinite(bent.X)) { r.Rotation.X = bent.X; r.Rotation.Y = bent.Y; r.Rotation.Z = bent.Z; r.Rotation.W = bent.W; }
                    if(shape.Bone == "j_f_bero_02") { tongueMid = i; tongueMidTurn = wave; }
                    else tongueTip = i;
                }
            }
            result[i] = r;
        }
        // (the tip hangs off the middle: swung down or up with it)
        if(tongueMid >= 0 && tongueTip >= 0 && result.TryGetValue(tongueMid, out var mid) && result.TryGetValue(tongueTip, out var tip)) {
            var pivot = ToVector(mid.Translation);
            var swung = pivot + Vector3.Transform(ToVector(tip.Translation) - pivot, tongueMidTurn);
            if(float.IsFinite(swung.X) && float.IsFinite(swung.Y) && float.IsFinite(swung.Z)) { tip.Translation.X = swung.X; tip.Translation.Y = swung.Y; tip.Translation.Z = swung.Z; result[tongueTip] = tip; }
        }
    }

    // (how much room a mouth has inside, opened round what's in it - m, half across, on the face the shape was made on;
    // a face bigger or smaller has as much more or less)
    private const float RoomRef = 0.018f;

    /// <summary>How thick something can be in this one's mouth without going through the cheeks - m, half across, as
    /// big as their face is and their body's scaled (0: no face found).</summary>
    private static unsafe float RoomNow(nint actor) {
        var pose = FacePose(actor);
        if(pose == null || !Root(actor, out _, out _, out var scale)) return 0f;
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        var fit = new List<(Vector3 Here, Vector3 There)>(MouthMarks.Length);
        foreach(var (name, there) in MouthMarks) { var i = FaceBone(pose, name); if(i >= 0 && i < count) fit.Add((ToVector(pose->ModelPose[i].Translation), there)); }
        if(!MouthFit(fit, out _, out var big, out _)) return 0f;
        var room = RoomRef * big * MathF.Max(scale.Y, 0.01f);
        return float.IsFinite(room) ? room : 0f;
    }

    // by character: the room in their mouth, measured on the UI side - the face as drawn, after Customize+ (the bend runs
    // before it, and would read a scaled head as it was)
    private readonly Dictionary<nint, float> rooms = ByAddress.Map<float>();

    /// <summary>(UI) Something's in this one's mouth: its room measured as their face is drawn now.</summary>
    internal void MeasureRoom(nint actor) {
        var room = RoomNow(actor);
        ByAddress.MakeRoom(rooms, 32, actor);
        if(room > 0f) rooms[actor] = room;
        else rooms.Remove(actor);
    }

    /// <summary>...as last measured (0: not yet, or no face found).</summary>
    internal float Room(nint actor) => rooms.TryGetValue(actor, out var room) ? room : 0f;

    private static readonly (string Bone, Vector3 At)[] MouthMarks = {
        ("j_f_eye_l", new(0.0250f, 0.0319f, 0.0390f)),
        ("j_f_eye_r", new(-0.0250f, 0.0319f, 0.0390f)),
        ("j_f_hana_l", new(0.0060f, 0.0010f, 0.0719f)),
        ("j_f_hana_r", new(-0.0060f, 0.0010f, 0.0719f)),
        ("j_f_uhana", new(0.0000f, 0.0187f, 0.0740f)),
        ("j_f_mayu_l", new(0.0448f, 0.0433f, 0.0464f)),
        ("j_f_mayu_r", new(-0.0448f, 0.0433f, 0.0464f)),
        ("j_f_miken_01_l", new(0.0147f, 0.0454f, 0.0659f)),
        ("j_f_miken_01_r", new(-0.0147f, 0.0454f, 0.0659f)),
        ("j_f_face", new(0.0000f, 0.0000f, 0.0000f)),
    };
}

/// <summary>A face's own directions, as the shape has them (left, up, out), how big it is, and whether its left and right are the other way round - by
/// where its marks are.</summary>
internal sealed record FaceFitted((Vector3 Here, Vector3 There)[] Marks, M3 Turn, float Size, bool Flipped) {
    internal Vector3 Here(Vector3 v) { var turn = Turn; return new((float)(turn[0, 0] * v.X + turn[0, 1] * v.Y + turn[0, 2] * v.Z), (float)(turn[1, 0] * v.X + turn[1, 1] * v.Y + turn[1, 2] * v.Z), (float)(turn[2, 0] * v.X + turn[2, 1] * v.Y + turn[2, 2] * v.Z)); }
}

internal sealed partial class Rig {
    internal int[]? MouthRows;                                              // (MouthShape's bones)
    internal bool MouthLogged;
    internal FaceFitted? MouthFit;                                          // (the face as it was last)
}
