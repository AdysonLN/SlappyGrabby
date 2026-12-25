using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Expression styles: a face held through a DPS instead of the reactive ones - captured from a posed face (dev: Capture
// my face) - and made to move: it builds as it goes on, the jaw and tongue sway, the eyes flutter and roll further at the
// peak, each thrust a kick through the brows and lids. The reactions still play on top, lighter, on the brows and cheeks
// only. Demo (dev): on you a while, thrusts and a climax faked, drool off the tongue's tip (Drool.cs).
public sealed partial class Plugin {
    // (Ahegao: eyes rolled up, brows raised, jaw dropped, tongue out)
    private static readonly FaceDelta[] FaceAhegao = {
        new("j_f_ago", new(-0.00000f, -0.00000f, -0.00000f), new(-0.00000f, -0.00000f, -0.14656f, 0.98920f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dhoho_l", new(-0.00034f, 0.00015f, -0.00041f), new(-0.01014f, 0.02025f, 0.01036f, 0.99969f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dhoho_r", new(-0.00037f, -0.00002f, 0.00041f), new(0.01014f, -0.02025f, 0.01036f, 0.99969f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dmemoto_l", new(0.00029f, 0.00123f, -0.00040f), new(0.01934f, -0.01375f, -0.02805f, 0.99932f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dmemoto_r", new(0.00024f, 0.00098f, 0.00086f), new(-0.01934f, 0.01375f, -0.02805f, 0.99932f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dmiken_l", new(0.00166f, -0.00097f, -0.00037f), new(0.00760f, 0.02384f, -0.03765f, 0.99898f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dmiken_r", new(0.00164f, -0.00106f, 0.00010f), new(-0.00760f, -0.02384f, -0.03765f, 0.99898f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dslip_l", new(-0.00472f, -0.00393f, -0.00104f), new(0.14327f, 0.00221f, 0.16057f, 0.97657f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dslip_r", new(-0.00500f, -0.00436f, -0.00100f), new(-0.14327f, -0.00221f, 0.16057f, 0.97657f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_eye_l", new(0.00003f, -0.00003f, 0.00001f), new(-0.00369f, -0.05984f, 0.06142f, 0.99631f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_eye_r", new(-0.00000f, -0.00002f, -0.00002f), new(0.00587f, 0.02938f, 0.08826f, 0.99565f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_hana_l", new(-0.00053f, 0.00026f, -0.00050f), new(0.00898f, -0.00311f, -0.00311f, 0.99995f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_hana_r", new(-0.00057f, 0.00006f, 0.00052f), new(-0.00898f, 0.00311f, -0.00311f, 0.99995f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_hoho_l", new(-0.00062f, 0.00269f, 0.00080f), new(0.01857f, -0.01459f, 0.04040f, 0.99890f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_hoho_r", new(-0.00061f, 0.00280f, 0.00023f), new(-0.01857f, 0.01459f, 0.04040f, 0.99890f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mab_l", new(0.00001f, -0.00002f, 0.00001f), new(0.03856f, 0.00155f, 0.06749f, 0.99697f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mab_r", new(0.00001f, -0.00002f, -0.00002f), new(-0.03856f, -0.00156f, 0.06749f, 0.99697f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mayu_l", new(-0.00161f, 0.00013f, -0.00059f), new(0.20042f, -0.02901f, -0.00404f, 0.97927f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mayu_r", new(-0.00165f, -0.00008f, 0.00047f), new(-0.20042f, 0.02901f, -0.00404f, 0.97927f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_miken_01_l", new(0.00582f, -0.00932f, 0.00056f), new(0.03662f, 0.00725f, -0.03593f, 0.99866f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_miken_01_r", new(0.00599f, -0.00849f, -0.00362f), new(-0.03662f, -0.00726f, -0.03593f, 0.99866f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mmayu_l", new(0.00026f, -0.00249f, 0.00099f), new(0.00262f, -0.03489f, -0.02279f, 0.99913f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mmayu_r", new(0.00038f, -0.00193f, -0.00184f), new(-0.00262f, 0.03489f, -0.02279f, 0.99913f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_shoho_l", new(-0.00171f, -0.00043f, -0.00187f), new(0.00614f, -0.01622f, -0.01138f, 0.99978f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_shoho_r", new(-0.00185f, -0.00108f, 0.00142f), new(-0.00614f, 0.01622f, -0.01138f, 0.99978f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_uhana", new(0.00056f, -0.00016f, -0.00001f), new(-0.00000f, 0.00000f, -0.00484f, 0.99999f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_ulip_01_l", new(-0.00237f, 0.00163f, 0.00013f), new(-0.00140f, 0.00993f, -0.00725f, 0.99992f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_ulip_01_r", new(-0.00236f, 0.00157f, 0.00030f), new(0.00384f, -0.00985f, -0.00725f, 0.99992f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_umlip_01_l", new(-0.00239f, -0.00037f, -0.00435f), new(0.01685f, 0.00826f, -0.00700f, 0.99980f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_umlip_01_r", new(-0.00272f, -0.00197f, 0.00372f), new(-0.01685f, -0.00826f, -0.00700f, 0.99980f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_uslip_l", new(-0.00958f, 0.00098f, -0.00047f), new(-0.06335f, -0.00761f, -0.45562f, 0.88788f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_uslip_r", new(-0.00984f, 0.00053f, -0.00019f), new(0.06335f, 0.00761f, -0.45562f, 0.88788f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_bero_01", new(0.04023f, 0.01215f, 0.00149f), new(-0.03663f, 0.07849f, -0.16072f, 0.98319f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dlip_01_l", new(0.00091f, -0.00119f, -0.00039f), new(0.01150f, 0.01212f, -0.16305f, 0.98648f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dlip_01_r", new(0.00092f, -0.00124f, -0.00014f), new(-0.01150f, -0.01212f, -0.16305f, 0.98648f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dmlip_01_l", new(-0.00191f, -0.00070f, -0.00362f), new(0.01546f, 0.01502f, -0.02936f, 0.99934f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dmlip_01_r", new(-0.00178f, -0.00207f, 0.00313f), new(-0.01546f, -0.01503f, -0.02936f, 0.99934f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabdn_01_l", new(-0.00000f, -0.00013f, 0.00001f), new(0.02435f, 0.00455f, -0.03013f, 0.99924f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabdn_01_r", new(-0.00001f, -0.00012f, -0.00006f), new(-0.02456f, -0.00323f, 0.02375f, 0.99941f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabup_01_l", new(0.00002f, 0.00002f, 0.00000f), new(0.00000f, 0.00000f, -0.09173f, 0.99578f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabup_01_r", new(0.00002f, 0.00002f, 0.00001f), new(0.00000f, 0.00000f, -0.07983f, 0.99681f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_miken_02_l", new(-0.01928f, 0.01945f, 0.00101f), new(-0.25419f, 0.21939f, 0.63794f, 0.69303f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_miken_02_r", new(-0.01920f, 0.01884f, 0.00522f), new(0.33577f, 0.00138f, 0.02625f, 0.94158f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_ulip_02_l", new(-0.00032f, 0.00121f, -0.00008f), new(0.05803f, 0.02003f, 0.00829f, 0.99808f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_ulip_02_r", new(-0.00031f, 0.00108f, 0.00054f), new(-0.05803f, -0.02003f, 0.00829f, 0.99808f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_umlip_02_l", new(0.00013f, 0.00063f, -0.00038f), new(0.00933f, 0.00276f, 0.00138f, 0.99995f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_umlip_02_r", new(0.00023f, 0.00042f, 0.00056f), new(-0.00933f, -0.00276f, 0.00138f, 0.99995f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_bero_02", new(-0.00791f, -0.00274f, -0.00105f), new(0.00076f, 0.00150f, -0.07731f, 0.99701f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dlip_02_l", new(0.00036f, 0.00079f, 0.00002f), new(-0.00898f, -0.00864f, -0.02798f, 0.99953f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dlip_02_r", new(0.00037f, 0.00079f, 0.00005f), new(0.00898f, 0.00864f, -0.02798f, 0.99953f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dmlip_02_l", new(0.00077f, 0.00040f, -0.00043f), new(-0.00898f, 0.00035f, -0.05528f, 0.99843f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_dmlip_02_r", new(0.00090f, 0.00015f, 0.00032f), new(0.00898f, -0.00035f, -0.05528f, 0.99843f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabdn_02out_l", new(-0.00002f, 0.00002f, 0.00000f), new(-0.01589f, 0.00000f, -0.00794f, 0.99984f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabdn_02out_r", new(-0.00002f, 0.00002f, 0.00001f), new(0.01589f, -0.00000f, -0.00794f, 0.99984f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabdn_03in_l", new(0.00002f, -0.00002f, -0.00000f), new(0.00587f, -0.00000f, -0.00276f, 0.99998f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabdn_03in_r", new(0.00001f, -0.00002f, -0.00001f), new(-0.00587f, 0.00000f, -0.00276f, 0.99998f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabup_02out_l", new(-0.00002f, 0.00003f, -0.00000f), new(-0.01589f, -0.00000f, -0.00794f, 0.99984f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabup_02out_r", new(-0.00002f, 0.00003f, 0.00001f), new(0.01589f, -0.00000f, -0.00794f, 0.99984f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabup_03in_l", new(0.00001f, -0.00002f, 0.00000f), new(0.00587f, -0.00000f, -0.00276f, 0.99998f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_mabup_03in_r", new(0.00001f, -0.00002f, -0.00001f), new(-0.00587f, -0.00000f, -0.00276f, 0.99998f), new(1.00000f, 1.00000f, 1.00000f)),
        new("j_f_bero_03", new(0.00000f, 0.00000f, 0.00000f), new(-0.00041f, -0.01351f, -0.03015f, 0.99945f), new(1.00000f, 1.00000f, 1.00000f)),
    };

    /// <summary>An expression style: its face (poses mixed, parts of them turned up or down), and how it moves - the
    /// eyes' flutter (rolled-up eyes), the jaw and tongue's sway, how hard a thrust kicks through it, blinks or not.</summary>
    // IDs go into presets and sync. Keep them stable when reordering or renaming the menu.
    internal sealed record ExprStyle(int Id, string Name, FaceDelta[] Face, float Flutter, float Sway, float Kick, bool Blinks, bool CapturedTongue, FacePreview? Preview = null);

    // (parts of a face, by its bones: for turning one up or down in a mix)
    internal static string FacePart(string bone) =>
        bone.StartsWith("j_f_bero") ? "tongue" : bone is "j_f_ago" or "j_ago" or "j_f_dago" ? "jaw" : bone.StartsWith("j_f_eye") ? "eyes" :
        bone.Contains("mab") ? "lids" : bone.Contains("ulip") || bone.Contains("uslip") || bone.Contains("umlip") ? "upperlip" :
        bone.Contains("dlip") || bone.Contains("dslip") || bone.Contains("dmlip") ? "lowerlip" :
        bone.Contains("mayu") || bone.Contains("miken") ? "brows" : "cheeks";

    /// <summary>Poses mixed into one: each's change taken that far (its parts turned up or down - "jaw=0.5,eyes=0").</summary>
    internal static FaceDelta[] MixFace(params (FaceDelta[] Pose, float Weight, string Parts)[] mix) {
        var order = new List<string>();
        var moves = new Dictionary<string, (Vector3 Move, Quaternion Turn, Vector3 Size)>();
        foreach(var (pose, weight, parts) in mix) {
            var by = new Dictionary<string, float>();
            foreach(var one in parts.Split(',', StringSplitOptions.RemoveEmptyEntries)) {
                var kv = one.Split('=');
                if(kv.Length == 2 && float.TryParse(kv[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f)) by[kv[0].Trim()] = f;
            }
            foreach(var d in pose) {
                var w = weight * (by.TryGetValue(FacePart(d.Bone), out var part) ? part : 1f);
                if(w == 0f) continue;
                if(!moves.TryGetValue(d.Bone, out var was)) { order.Add(d.Bone); was = (Vector3.Zero, Quaternion.Identity, Vector3.One); }
                moves[d.Bone] = (was.Move + d.Move * w, Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, d.Turn, w) * was.Turn), was.Size + (d.Size - Vector3.One) * w);
            }
        }
        var result = new FaceDelta[order.Count];
        for(var i = 0; i < order.Count; i++) { var m = moves[order[i]]; result[i] = new FaceDelta(order[i], m.Move, m.Turn, m.Size); }
        return result;
    }

    // (made when first wanted: the poses they mix are other files' statics - not to be read before they're set)
    private static readonly Lazy<ExprStyle[]> Previews = new(MakePreviews);
    private const int AhegaoStyle = 18;
    private static ExprStyle[] ExprStyles => Previews.Value;
    private static readonly Lazy<Dictionary<int, ExprStyle>> StyleIds = new(() => {
        var index = new Dictionary<int, ExprStyle>();
        foreach(var style in ExprStyles) index.Add(style.Id, style);
        return index;
    });
    internal static ExprStyle? ReactiveStyle(int id) =>
        id > 0 && StyleIds.Value.TryGetValue(id, out var style) ? style : null;
    private int exprStyleIndex;
    private static string[]? exprStyleNames;
    private static string[] ExprStyleNames => exprStyleNames ??= ["Automatic", .. Array.ConvertAll(ExprStyles, x => x.Name)];

    // ---------------------------------------------------------------- the demo (dev)

    private double exprDemoStart = -1, exprDemoUntil = -1, exprDemoNextHit, exprDemoClimaxAt = -1;
    private volatile int exprDemoAsk;   // 1 single, 2 cycle, -1 stop
    private bool exprCycling;
    private nint exprDemoActor;
    internal bool ExpressionDemoOn => exprDemoUntil > 0;
    private void SelectExpression(int index) {
        exprStyleIndex = (index + ExprStyleNames.Length) % ExprStyleNames.Length;
        exprDemoAsk = 1;
    }
    private const double ExprDemoLength = 30;

    /// <summary>Play all cycles through the eight named styles. A single demo can also use Automatic.</summary>
    private void ExpressionDemoStep(double now, Action<nint, bool, bool> mood) {
        var ask = exprDemoAsk;
        exprDemoAsk = 0;
        if(ask < 0 || !config.Enabled || SelfLalafell || SelfActor() is not { } self || DrawnLalafell(self.Address)) {
            ExpressionDemoEnd();
            return;
        }
        if(exprDemoActor != 0 && self.Address != exprDemoActor) ExpressionDemoEnd();
        if(ask == 0 && now >= exprDemoUntil) {
            if(!exprCycling || exprStyleIndex + 1 >= ExprStyleNames.Length) { ExpressionDemoEnd(); return; }
            exprStyleIndex++;
            ask = 2;
        } else if(ask == 2) exprStyleIndex = 1;
        var style = exprStyleIndex == 0 ? null : ExprStyles[exprStyleIndex - 1];
        if(ask > 0) {
            exprCycling = ask == 2;
            exprDemoActor = self.Address;
            exprDemoStart = now;
            exprDemoUntil = now + (exprCycling ? PreviewSeconds : ExprDemoLength);
            exprDemoNextHit = now + 1.2;
            exprDemoClimaxAt = now + ExprDemoLength - 8;
        }
        mood(self.Address, false, false);
        if(!faceMoods.TryGetValue(self.Address, out var m)) { ExpressionDemoEnd(); return; }
        m.Style = style;
        if(ask > 0) {
            m.Motion = new FaceMotion();
            m.StyleAt = m.StyleStart = now;
            m.LastImpact = -10;
            m.Arousal = m.ArousalShown = .15f;
            m.Kick = m.StyleMouth = 0;
            m.ImpactStrength = 1;
            m.Flash = m.Prev = null;
            m.NextBlink = now + 3.2;
            m.BlinkAt = -10;
        }
        // The gallery is a direct keyframe comparison. Demo runs the live face driver,
        // with quiet gaps, changing impact speed and the same wave clock as the body.
        if(exprCycling) return;
        var t = (now - exprDemoStart) / (ExprDemoLength - 8);
        if(t < 1 && now >= exprDemoNextHit && (t < .34 || t > .46)) {
            exprDemoNextHit = now + 1.22 - .95 * t;
            FaceImpact(self.Address, (float)(.14 + 2.7 * t * t));
        }
        if(now < exprDemoClimaxAt) FaceDrive(self.Address, (float)(.15 + .7 * t));
        else if(exprDemoClimaxAt > 0) {
            m.Motion.ReceiverAt = exprDemoClimaxAt;
            exprDemoClimaxAt = -1;
            FaceDrive(self.Address, 1f, 3);
        }
    }

    private void ExpressionDemoEnd() {
        if(faceMoods.TryGetValue(exprDemoActor, out var m)) {
            m.Style = null;
            m.Motion = new FaceMotion();
            m.LastImpact = -10;
            m.Arousal = m.ArousalShown = .15f;
            m.Kick = m.StyleMouth = 0;
            m.Flash = m.Prev = null;
            if(!m.In) m.Show = 0;
        }
        exprDemoActor = 0;
        exprCycling = false;
        exprDemoUntil = exprDemoStart = -1;
    }

    // ---------------------------------------------------------------- the style, moving

    // (the reactions on top of a style: these left to the style - its mouth, tongue, eyes and lids)
    private static HashSet<string>? styleKept;
    internal static HashSet<string> StyleKeptSet() {
        var set = new HashSet<string>(MouthBoneSet());
        foreach(var d in FaceAhegao) if(d.Bone.Contains("lip") || d.Bone.Contains("mab") || d.Bone.StartsWith("j_f_eye")) set.Add(d.Bone);
        return set;
    }

    private static HashSet<string>? styleSkipMouth;
    /// <summary>What the reactions leave alone over a style: its own bones (and the mouth's, when it's in use).</summary>
    internal static HashSet<string> StyleSkip(HashSet<string>? mouth) {
        styleKept ??= StyleKeptSet();
        if(mouth == null) return styleKept;
        if(styleSkipMouth == null) { styleSkipMouth = new HashSet<string>(styleKept); styleSkipMouth.UnionWith(mouth); }
        return styleSkipMouth;
    }

    private readonly Dictionary<nint, FaceDelta[]> styleNow = ByAddress.Map<FaceDelta[]>();
    private readonly Dictionary<nint, FaceDelta[]> styleNowMouth = ByAddress.Map<FaceDelta[]>();   // (a combined idle face's mouth: its own)

    /// <summary>The style as it is this frame: each bone's change scaled - built up by how far gone, the jaw and tongue
    /// swaying slowly, rolled eyes fluttering a little (further at the peak), a thrust's kick through the brows, lids and
    /// jaw - eased in and out, never a jump (a kick that snapped in twitched the face).</summary>
    private FaceDelta[] StyleMoving(nint actor, FaceMood m, ExprStyle style, double now, bool mouthPart = false) {
        var face = style.Face;
        var buffers = mouthPart ? styleNowMouth : styleNow;
        if(!buffers.TryGetValue(actor, out var into) || into.Length != face.Length) {
            ByAddress.MakeRoom(buffers, 32, actor);
            buffers[actor] = into = new FaceDelta[face.Length];
        }
        if(m.Idle && style.Preview is { } idle) {
            var f = m.Motion;
            BlendRegions(style, idle, into, f.IdleEyes, f.IdleBrows, f.IdleCheeks, f.IdleMouth);
            if(style.Id == 217) {
                for(int i=0;i<into.Length;i++)
                    if(idle.Regions[i]==FaceRegion.Cheeks && into[i].Bone.EndsWith("_r",StringComparison.Ordinal))
                        into[i]=BetweenPoses(face[i],idle.Accent[i],1-f.IdleCheeks);
            }
            return into;
        }
        if(actor == exprDemoActor && exprCycling && style.Preview is { } preview) {
            AnimatePreview(style, preview, now - m.StyleStart, into);
            return into;
        }
        var dt = (float)Math.Clamp(now - m.StyleAt, 0, 0.05);
        m.StyleAt = now;
        var t = (float)now + (float)((long)(actor >> 4) % 97);   // (each face its own sway)
        if(style.Preview is { } live) {
            AnimateReactive(style, live, m, now, dt, into);
            return into;
        }
        var motion = m.Motion;
        var energy = Math.Clamp(m.ArousalShown + .18f * motion.Pace + .22f * motion.Voice + .42f * motion.Tension - .38f * motion.Rest, 0, 1);
        var built = .57f + .43f * energy;
        var kick = MathF.Max(m.Kick, motion.Wave) * style.Kick;
        var peak = Math.Clamp((energy - .75f) / .25f, 0f, 1f);
        var sway = style.Sway;
        for(var i = 0; i < face.Length; i++) {
            var d = face[i];
            var k = built;
            var extra = Quaternion.Identity;
            switch(FacePart(d.Bone)) {
                case "jaw": k = built * (1f + 0.06f * sway * MathF.Sin(t * 1.3f)) + 0.08f * kick + .09f * motion.Voice; break;
                case "tongue":
                    k = built * (1f + 0.05f * sway * MathF.Sin(t * 1.7f));
                    var deep = d.Bone == "j_f_bero_01" ? 0.4f : d.Bone == "j_f_bero_02" ? 0.8f : 1f;
                    extra = Quaternion.CreateFromYawPitchRoll(0.05f * sway * deep * MathF.Sin(t * 1.9f), 0f, 0.05f * sway * deep * MathF.Sin(t * 2.3f + deep * 1.3f) - 0.04f * kick * deep);
                    break;
                case "eyes": k = built * (1f + 0.25f * peak * style.Flutter + 0.025f * style.Flutter * (MathF.Sin(t * 5.1f) + MathF.Sin(t * 7.3f + 1.1f))); break;
                case "brows": k = built * (1f + 0.2f * kick); break;
                case "lids": k = built * (1f + 0.12f * kick); break;
            }
            var turn = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, d.Turn, k) * extra);
            into[i] = new FaceDelta(d.Bone, d.Move * k, turn, Vector3.One + (d.Size - Vector3.One) * k);
        }
        return into;
    }

}
