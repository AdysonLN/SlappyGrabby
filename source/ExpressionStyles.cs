using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Expression styles: a face held through a DPS instead of the reactive ones - captured from a posed face (dev: Capture
// my face) - and made to move: it builds as it goes on, the jaw and tongue sway, the eyes flutter and roll further at the
// peak, each thrust a kick through the brows and lids. The reactions still play on top, lighter, on the brows and cheeks
// only. Demo (dev): on you a while, thrusts and a climax faked, drool off the tongue's tip (Drool.cs).
/// <summary>An expression style: its face (poses mixed, parts of them turned up or down), and how it moves - the
/// eyes' flutter (rolled-up eyes), the jaw and tongue's sway, how hard a thrust kicks through it, blinks or not.</summary>
// IDs go into presets and sync. Keep them stable when reordering or renaming the menu.
internal sealed record ExprStyle(int Id, string Name, FaceDelta[] Face, float Flutter, float Sway, float Kick, bool Blinks, bool CapturedTongue, FacePreview? Preview = null);

// Two poses per preview. Match up the bones once, including neutral targets for bones
// only present in one pose. The render loop reuses the same output buffer as the other styles.
internal enum FaceBeat { Smile, Laugh, Surprise, Slow, Flutter }
internal enum FaceRegion { Eyes, Brows, Cheeks, Mouth, Tongue }
internal sealed record FacePreview(FaceDelta[] Accent, FaceRegion[] Regions, FaceBeat Beat);

/// <summary>The styles there are, and what goes by which one it is. Used by name alone (Globals.cs).</summary>
internal static class ExpressionStyles {
    // (made when first wanted: the poses they mix are other files' statics - not to be read before they're set)
    internal static readonly Lazy<ExprStyle[]> Previews = new(MakePreviews);
    internal const int AhegaoStyle = 18;
    internal static ExprStyle[] ExprStyles => Previews.Value;
    private static readonly Lazy<Dictionary<int, ExprStyle>> StyleIds = new(() => {
        var index = new Dictionary<int, ExprStyle>();
        foreach(var style in ExprStyles) index.Add(style.Id, style);
        return index;
    });
    internal static ExprStyle? ReactiveStyle(int id) =>
        id > 0 && StyleIds.Value.TryGetValue(id, out var style) ? style : null;
    private static string[]? exprStyleNames;
    internal static string[] ExprStyleNames => exprStyleNames ??= ["Automatic", .. Array.ConvertAll(ExprStyles, x => x.Name)];

    internal static void PickFaceStyle(int id, ref int selected, ref bool tongue) {
        selected = id;
        if(id == AhegaoStyle) tongue = true;
    }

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
}

public sealed partial class Plugin {
    private int exprStyleIndex;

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
