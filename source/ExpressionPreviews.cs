using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

internal static class ExpressionPreviews {
    // Two poses per preview. Match up the bones once, including neutral targets for bones
    // only present in one pose. The render loop reuses the same output buffer as the other styles.
    internal enum FaceBeat { Smile, Laugh, Surprise, Slow, Flutter }
    internal enum FaceRegion { Eyes, Brows, Cheeks, Mouth, Tongue }
    internal sealed record FacePreview(FaceDelta[] Accent, FaceRegion[] Regions, FaceBeat Beat);
    internal const double PreviewSeconds = 6;

    internal static FaceRegion PreviewRegion(string bone) => FacePart(bone) switch {
        "eyes" or "lids" => FaceRegion.Eyes,
        "brows" => FaceRegion.Brows,
        "jaw" or "upperlip" or "lowerlip" => FaceRegion.Mouth,
        "tongue" => FaceRegion.Tongue,
        _ => FaceRegion.Cheeks
    };

    internal static FaceDelta NeutralDelta(string bone) => new(bone, Vector3.Zero, Quaternion.Identity, Vector3.One);
    internal static FaceDelta BetweenPoses(FaceDelta a, FaceDelta b, float t) =>
        new(a.Bone, Vector3.Lerp(a.Move, b.Move, t), Quaternion.Normalize(Quaternion.Slerp(a.Turn, b.Turn, t)), Vector3.Lerp(a.Size, b.Size, t));

    internal static ExprStyle[] MakePreviews() {
        // Keep the jaw and lips from the same recording. Eyelids, brows and cheeks can each
        // tell a different part of the expression. Keep the original IDs in presets and sync.
        static FaceDelta[] Pose(FaceDelta[] mouth, FaceDelta[] eyes, FaceDelta[] brows, FaceDelta[] cheeks,
            float lips = 1, float lids = 1, float brow = 1, float cheek = 1, float roll = 0) {
            var bones = new Dictionary<string, FaceDelta>();
            void Put(FaceDelta d, float weight) => bones[d.Bone] = BetweenPoses(NeutralDelta(d.Bone), d, weight);
            void Part(FaceDelta[] pose, FaceRegion region, float weight) {
                foreach(var d in pose) if(PreviewRegion(d.Bone) == region) Put(d, weight);
            }
            Part(mouth, FaceRegion.Mouth, lips);
            Part(eyes, FaceRegion.Eyes, lids);
            Part(brows, FaceRegion.Brows, brow);
            Part(cheeks, FaceRegion.Cheeks, cheek);
            if(roll > 0) foreach(var d in FaceAhegao)
                if(d.Bone is "j_f_eye_l" or "j_f_eye_r") Put(d, roll);
            return new List<FaceDelta>(bones.Values).ToArray();
        }

        var previews = new List<ExprStyle>();
        void Add(int id, string name, FaceDelta[] from, FaceDelta[] to, FaceBeat beat, bool blinks = true) {
            var index = new Dictionary<string, int>();
            foreach(var d in from) index.TryAdd(d.Bone, index.Count);
            foreach(var d in to) index.TryAdd(d.Bone, index.Count);
            var a = new FaceDelta[index.Count];
            var b = new FaceDelta[index.Count];
            var regions = new FaceRegion[index.Count];
            foreach(var (bone, i) in index) {
                a[i] = b[i] = NeutralDelta(bone);
                regions[i] = PreviewRegion(bone);
            }
            foreach(var d in from) a[index[d.Bone]] = d;
            foreach(var d in to) b[index[d.Bone]] = d;
            previews.Add(new(id, name, a, 0, 0, 0, blinks, false, new FacePreview(b, regions, beat)));
        }

        Add(18, "Ahegao",
            Pose(FaceGasp, FaceGasp, FaceWorried, FaceGasp, lips: .82f, roll: .62f),
            Pose(FaceGasp, FaceWince, FaceGasp, FaceWince, roll: 1f), FaceBeat.Flutter, false);
        Add(1, "Warm Smile",
            Pose(FaceSmile, FaceRelaxed, FaceCalm, FaceSmile, lips: .55f, cheek: .5f),
            Pose(FaceSmile, FaceGiverSmile, FaceSmile, FaceSmile, brow: .55f), FaceBeat.Smile);
        Add(2, "Excited",
            Pose(FaceGiverSmile, FaceWorried, FaceWorried, FaceRelaxed, brow: .7f),
            Pose(FaceSmile, FaceGiverLidded, FaceWorried, FaceSmile, lips: .72f, lids: .85f), FaceBeat.Slow);
        Add(4, "Smirk",
            Pose(FaceSmirk, FaceGiverFocus, FaceGiverStrain, FaceSmirk, lids: .65f, brow: .6f),
            Pose(FaceSmirk, FaceSmirk, FaceGasp, FaceSmile, lips: 1.08f, brow: .8f), FaceBeat.Smile);
        Add(8, "Super eepy",
            Pose(FaceWorried, FaceWorried, FaceWorried, FaceWorried),
            Pose(FaceWince, FaceBlink, FaceWince, FaceWince, lids: .92f), FaceBeat.Slow, false);
        Add(9, "Needy",
            Pose(FaceGiverStrain, FaceGiverFocus, FaceGiverStrain, FaceGiverFocus, lids: .55f),
            Pose(FaceWince, FaceGiverFocus, FaceGiverStrain, FaceWince), FaceBeat.Smile);
        Add(12, "Eepy",
            Pose(FaceRelaxed, FaceRelaxed, FaceRelaxed, FaceRelaxed),
            Pose(FaceGiverOpen, FaceGiverLidded, FaceCalm, FaceRelaxed, lids: .9f), FaceBeat.Slow);
        Add(14, "Eyes rolling back",
            Pose(FaceGasp, FaceGiverSmile, FaceGasp, FaceGasp, lips: .64f, roll: .45f),
            Pose(FaceGasp, FaceWince, FaceWince, FaceWince, roll: 1f), FaceBeat.Slow, false);
        return previews.ToArray();
    }

    internal static void AnimatePreview(ExprStyle style, FacePreview preview, double elapsed, FaceDelta[] output) {
        static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
        static float Pulse(float t, float start, float rise, float hold, float fall) =>
            Ease((t - start) / rise) * (1 - Ease((t - start - rise - hold) / fall));
        float Motion(float t) => preview.Beat switch {
            FaceBeat.Laugh => Pulse(t, .8f, .27f, 1.25f, .65f) * (.8f + .2f * MathF.Cos(13 * (t - 1.1f)))
                + Pulse(t, 3.35f, .3f, .4f, .8f),
            FaceBeat.Surprise => Pulse(t, .83f, .24f, .68f, 1.32f) + .55f * Pulse(t, 3.68f, .32f, .27f, .79f),
            FaceBeat.Slow => Pulse(t, .52f, 1.7f, .9f, 1.95f),
            FaceBeat.Flutter => Pulse(t, .56f, 1.23f, 1.55f, 1.7f),
            _ => Pulse(t, .45f, .96f, .57f, 1.13f) + .72f * Pulse(t, 3.35f, .68f, .35f, .94f)
        };
        var time = (float)(elapsed % PreviewSeconds);
        var eyes = Motion(time);
        if(preview.Beat == FaceBeat.Flutter) eyes *= .87f + .13f * MathF.Cos(13 * time);
        var brows = Motion(time + .07f);
        var cheeks = Motion(time - .05f);
        var mouth = Motion(time - .12f);
        BlendRegions(style, preview, output, eyes, brows, cheeks, mouth);
    }

    // Live poses use the same two keyframes as the demo. Drive their blend from the actor's
    // own activity. Only the demo follows a fixed timeline.
    internal static void AnimateReactive(ExprStyle style, FacePreview preview, FaceMood m, double now, float dt, FaceDelta[] output) {
        var motion = m.Motion;
        var energy = Math.Clamp((m.ArousalShown - .15f) / .85f + .22f * motion.Pace + .36f * motion.Tension - .42f * motion.Rest, 0f, 1f);
        var hit = MathF.Max(m.Kick, motion.Wave);
        var age = (float)(now - m.StyleStart);
        var breath = .5f + .5f * MathF.Sin(1.65f * age);
        var accent = preview.Beat switch {
            FaceBeat.Slow => .12f + .5f * energy + .26f * hit + .12f * breath,
            FaceBeat.Surprise => .12f * energy + .93f * hit,
            FaceBeat.Laugh => .19f * energy + .88f * hit,
            FaceBeat.Flutter => .1f + .53f * energy + .42f * hit,
            _ => .12f + .38f * energy + .46f * hit + .08f * breath
        };
        accent = Math.Clamp(accent + .18f * motion.Voice + .14f * motion.Wave, 0, 1);
        var eyes = accent;
        if(preview.Beat == FaceBeat.Flutter) {
            eyes *= 1f - (.04f + .16f * energy) * (.5f + .5f * MathF.Sin(age * 13f));
        }
        var lag = preview.Beat switch { FaceBeat.Slow => .26f, FaceBeat.Laugh => .055f, _ => .11f };
        m.StyleMouth += (accent - m.StyleMouth) * (1f - MathF.Exp(-dt / lag));
        BlendRegions(style, preview, output, eyes, accent, (accent + m.StyleMouth) * .5f, m.StyleMouth);
    }

    internal static void BlendRegions(ExprStyle style, FacePreview preview, FaceDelta[] output,
        float eyes, float brows, float cheeks, float mouth) {
        for(var i = 0; i < output.Length; i++) {
            var w = preview.Regions[i] switch {
                FaceRegion.Eyes => eyes, FaceRegion.Brows => brows, FaceRegion.Cheeks => cheeks,
                _ => mouth
            };
            output[i] = BetweenPoses(style.Face[i], preview.Accent[i], w);
        }
    }
}
