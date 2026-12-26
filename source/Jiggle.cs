using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using OralSet = (bool Bob, float BobSpeed, float BobFrom, float BobTo, bool Lick, float LickSpeed, float LickLength, bool Tongue, float LickVolume);

namespace GrabbySlappy;

// Jiggle under DPS: soft flesh simulated on top of the animation, both bodies. Each soft part a weight a few centimetres
// along its bone, pulled after it by a spring (how fast it bounces back, how soon that dies down); how far the weight
// trails is the part's movement - a swing, a slide, a twist - rounded off near its most. Impacts - the shaft's base
// reaching the opening, one per thrust - shove every part (spread over 4 frames, so it reads as a shove, not a snap), as
// hard as the two closed in. The belly swells instead: on the one being entered it follows how deep the shaft is - up
// going in, held while inside, down coming out - with a wobble on each impact. The giver's doesn't.
internal sealed partial class Jiggles(ActorSettings whose, Reactions reactions, Plaps plaps, Voices voices, Tally tally, MouthSounds mouthSounds,
    Jiggles.ToyNotes toys, Func<nint, bool> standIn, Func<nint, bool> bulgeBone, float looseWithin) {
    internal sealed record ToyNotes(Action<nint, nint, float> Depth, Action<nint, nint, int, float> Stroke, Action<ToyHit, nint, nint, float> Hit);
    private enum JiggleKind { Thigh, Breast, Butt }
    internal const int JiggleBreasts = 0, JiggleButt = 1, JiggleThighs = 2, JiggleBelly = 3;
    internal static readonly string[] JiggleNames = { "Breasts", "Butt", "Thighs", "Belly" };

    // (how it jiggles - every part's spring sped up or slowed, its bounce dying down sooner or later, and how far it goes)
    internal static readonly string[] JiggleStyleNames = { "Classic", "Jello", "Soft", "Firm", "Bouncy", "Heavy" };
    private static readonly (float Hz, float Damp, float Amp)[] JiggleStyles = {
        (1f, 1f, 1f),          // Classic: as it was
        (1.8f, 0.35f, 1.1f),   // Jello: quick, wobbling on and on
        (0.7f, 0.8f, 1.2f),    // Soft: slow and loose, settling gently
        (1.6f, 1.6f, 0.6f),    // Firm: quick and small, settled at once
        (1.2f, 0.5f, 1.15f),   // Bouncy: springy, bouncing a while
        (0.6f, 1.1f, 1.4f),    // Heavy: slow, big swings
    };

    internal static int JiggleStyleCount => JiggleStyles.Length;

    /// <summary>Your own: each part's style - breasts, butt, thighs, belly.</summary>
    internal static int[] JigglePartStyles(Settings config) {
        if(config.JigglePartStyle is not { Length: 4 }) {
            var was = Math.Clamp(config.JiggleStyle, 0, JiggleStyles.Length - 1);   // (from when one style went for every part)
            config.JigglePartStyle = new[] { was, was, was, was };
        }
        for(var i = 0; i < 4; i++) config.JigglePartStyle[i] = Math.Clamp(config.JigglePartStyle[i], 0, JiggleStyles.Length - 1);
        return config.JigglePartStyle;
    }

    /// <summary>Whose jiggle style a part has: yours on you, a pair's on them (as they sent it) - anyone else, yours.</summary>
    private int JiggleStyleIndex(nint actor, int part) {
        var styles = whose.Mine(actor) ? JigglePartStyles(whose.Yours()) : whose.JiggleStyle(actor) ?? JigglePartStyles(whose.Yours());
        return Math.Clamp(part >= 0 && part < styles.Length ? styles[part] : 0, 0, JiggleStyles.Length - 1);
    }

    private (float Hz, float Damp, float Amp) JiggleStyleOf(nint actor, int part) => JiggleStyles[JiggleStyleIndex(actor, part)];

    /// <summary>A soft part: its bone, which side (-1 left, 1 right), its spring (Hz, damping), how much of the lag is
    /// used, how hard an impact shoves it, how far along the bone the weight hangs (m), its most (degrees - or m, a
    /// slide), its twist on an impact (degrees: taken / given) and that twist's own spring (Hz), its strength (taken /
    /// given) and which setting it's under.</summary>
    private readonly record struct JiggleSpec(string Bone, JiggleKind Kind, int Side, float Hz, float Damp, float Use, float Kick, float Tip, float Most,
        float SpinTaken, float SpinGiven, float SpinHz, float StrengthTaken, float StrengthGiven, int Setting);

    private static readonly JiggleSpec[] JiggleSpecs = {
        new("j_asi_a_l", JiggleKind.Thigh, -1, 6f, 0.35f, 1.5f, 1f, 0.25f, 8f, 20f, 15f, 3.5f, 1.2f, 1.2f, JiggleThighs),
        new("j_asi_a_r", JiggleKind.Thigh, 1, 6f, 0.35f, 1.5f, 1f, 0.25f, 8f, 20f, 15f, 3.5f, 1.2f, 1.2f, JiggleThighs),
        // (the breasts: the game's own breast bones - every body has them - all that hangs on them along: a modded body's
        // extra breast bones, a thick chest's)
        new("j_mune_l", JiggleKind.Breast, -1, 1.6f, 0.22f, 0.55f, 1f, 0.08f, 28f, 8f, 8f, 1.8f, 1.25f, 1.25f, JiggleBreasts),
        new("j_mune_r", JiggleKind.Breast, 1, 1.6f, 0.22f, 0.55f, 1f, 0.08f, 28f, 8f, 8f, 1.8f, 1.25f, 1.25f, JiggleBreasts),
        new("iv_shiri_l", JiggleKind.Butt, -1, 2f, 0.35f, 1.5f, 1f, 0.10f, 0.10f, 32f, 20f, 2f, 1f, 0.5f, JiggleButt),
        new("iv_shiri_r", JiggleKind.Butt, 1, 2f, 0.35f, 1.5f, 1f, 0.10f, 0.10f, 32f, 20f, 2f, 1f, 0.5f, JiggleButt),
    };
    private static readonly float[] JiggleSpread = { 0.35f, 0.35f, 0.2f, 0.1f };
    internal const float JiggleRandom = 0.3f;
    private const float JiggleButtTilt = 12f;          // (degrees, at the slide's most)
    private const float JiggleBellyMost = 0.2f;        // (how much wider, at 100%)
    private const float JiggleBellyTaken = 3f;
    private const float JiggleBellyAcross = 0.3f;     // (to the sides at most - as wide as 300% got)
    private const float JiggleBellyHz = 3f, JiggleBellyDamp = 0.35f;

    private sealed class JigglePart {
        public bool On;
        public Vector3 Lag, LagSpeed, TipWas, TipSpeed;
        public float Spin, SpinSpeed;
        public float ShownAngle, ShownSlide, ShownDelta;   // (debug: how far off the animation it was drawn last frame, and how much that changed)
        public readonly Vector3[] Push = new Vector3[4];
        public readonly float[] SpinPush = new float[4];
        public int Head;
    }

    private sealed class JiggleRun {
        public double Seen;
        public bool SlapOnly;              // (only here for a slapped thigh: nothing else of it moves)
        public bool Taken;                 // (being entered, the last we knew: the bigger twists, the belly by depth)
        public float Depth = -1f;          // (how deep the shaft is in, 0 to 1, this frame - -1: not being entered)
        public float Swell, Pulse, PulseSpeed;
        public float Fill;                 // (full of it: the belly swollen this much more - BellyFill.cs)
        public readonly float[] PulsePush = new float[4];
        public int PulseHead;
        public readonly JigglePart[] Parts = new JigglePart[JiggleSpecs.Length];
        public readonly ReactSpring Upper = new(), Hips = new();   // (the whole body taking it - React.cs)
        public JiggleRun() { for(var i = 0; i < Parts.Length; i++) Parts[i] = new JigglePart(); }
    }

    private sealed class JiggleThrust {
        public float FarWas = float.NaN, Top, Fastest;
        public double LastImpact;
    }

    private readonly Dictionary<nint, JiggleRun> jiggleRuns = ByAddress.Map<JiggleRun>();
    private readonly Dictionary<(nint From, nint On), JiggleThrust> jiggleThrusts = ByAddress.Map<(nint From, nint On), JiggleThrust>(k => k.From, k => k.On);
    private readonly WrittenOn<Written> jiggleWritten = new();
}

/// <summary>What pairs send of their jiggle and reactions. A GPose actor's own style takes the same way through.</summary>
internal sealed partial class JiggleSync(Bellies bellies, Func<Settings, OralSet> oralMine) {
    internal void JiggleState(StringBuilder text, Settings config) {
        // (sent with your DPS switched off too: a pair you allow DPS with still has it on their screen - they drew you
        // with their own jiggle, mouth and holes then, not yours)
        if(SelfLalafell) return;
        var s = JiggleSettings(config);
        var style = JigglePartStyles(config);
        var (from, to) = BellyDepths(config);
        var o = oralMine(config);   // (the speeds as they go now: pairs show yours the same)
        text.Append(CultureInfo.InvariantCulture, $",\"jg\":[{s[0]:0.##},{s[1]:0.##},{s[2]:0.##},{s[3]:0.##}],\"jgd\":[{from:0.###},{to:0.###}],\"jgs\":[{style[0]},{style[1]},{style[2]},{style[3]}],\"mo\":[{(config.MouthOpens ? 1 : 0)},{Math.Clamp(config.MouthJaw, 0f, 40f):0.#},{(config.ThroatOn ? Math.Clamp(config.ThroatStrength, 0f, 3f) : 0f):0.##},{Math.Clamp(config.ThroatDepthFrom, 0f, ThroatDeepest):0.###},{Math.Clamp(config.ThroatDepthTo, 0f, ThroatDeepest):0.###},{(config.BjSucks ? 1 : 0)},{(config.BjGags ? 1 : 0)},{Math.Clamp(config.BjVolume, 0f, 2f):0.##},{Math.Clamp(config.BjSuckSound, 0, BjSuckNames.Length - 1)},{Math.Clamp(config.BjGagSound, 0, BjGagNames.Length - 1)},{Math.Clamp(config.BjGagVolume, 0f, 2f):0.##},{(o.Bob ? 1 : 0)},{o.BobSpeed:0.#},{o.BobFrom:0.###},{o.BobTo:0.###},{(o.Lick ? 1 : 0)},{o.LickSpeed:0.#},{o.LickLength:0.###},{(o.Tongue ? 1 : 0)},{o.LickVolume:0.##},{Math.Clamp(config.OralLickGap, -20f, 20f):0.#},{Math.Clamp(config.OralRimGap, -20f, 20f):0.#}],\"ho\":[{(config.PussyOpens ? 1 : 0)},{Math.Clamp(config.PussyStrength, 0f, 2f):0.##},{(config.ButtholeOpens ? 1 : 0)},{Math.Clamp(config.ButtholeStrength, 0f, 2f):0.##}],\"hg\":[{(config.PussyGapes ? 1 : 0)},{(config.ButtholeGapes ? 1 : 0)}],\"bf\":{bellies.BellyFillSent(config):0.##},\"tj\":[{Math.Clamp(config.TitsMove, 0f, 2f):0.##},{Math.Clamp(config.TitsBob, 0f, 3f):0.##},{Math.Clamp(config.TitsDepth, -0.1f, 0.04f):0.###},{(config.TitsMirror ? 1 : 0)}]");
    }

    internal static void ReceiveJiggle(RemotePlayer remote, JsonElement d) {
        if(!d.TryGetProperty("jg", out var list) || list.ValueKind != JsonValueKind.Array) { remote.Jiggles.Jiggle = null; return; }
        var got = new float[4];
        var i = 0;
        foreach(var v in list.EnumerateArray()) {
            if(i >= 4) break;
            got[i] = v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var f) && float.IsFinite(f) ? Math.Clamp(f, 0f, JiggleMostOf(i)) : 1f;
            i++;
        }
        remote.Jiggles.Jiggle = i == 4 ? got : null;
        remote.Jiggles.JiggleStyle = null;
        if(d.TryGetProperty("jgs", out var style)) {
            if(style.ValueKind == JsonValueKind.Number && style.TryGetInt32(out var one)) { one = Math.Clamp(one, 0, JiggleStyleCount - 1); remote.Jiggles.JiggleStyle = new[] { one, one, one, one }; }
            else if(style.ValueKind == JsonValueKind.Array && style.GetArrayLength() == 4) {
                var each = new int[4];
                for(var p = 0; p < 4; p++) each[p] = style[p].ValueKind == JsonValueKind.Number && style[p].TryGetInt32(out var v) ? Math.Clamp(v, 0, JiggleStyleCount - 1) : 0;
                remote.Jiggles.JiggleStyle = each;
            }
        }
        remote.Mouth.MouthOpens = null; remote.Mouth.MouthJaw = null; remote.Mouth.Throat = null; remote.Mouth.ThroatDepth = null; remote.Mouth.Bj = null; remote.Mouth.Oral = null; remote.Mouth.LickGap = null;
        if(d.TryGetProperty("mo", out var mouth) && mouth.ValueKind == JsonValueKind.Array && mouth.GetArrayLength() >= 2 &&
           mouth[0].ValueKind == JsonValueKind.Number && mouth[1].ValueKind == JsonValueKind.Number &&
           mouth[0].TryGetInt32(out var mouthOn) && mouth[1].TryGetSingle(out var mouthJaw) && float.IsFinite(mouthJaw)) {
            remote.Mouth.MouthOpens = mouthOn != 0;
            remote.Mouth.MouthJaw = Math.Clamp(mouthJaw, 0f, 40f);
            if(mouth.GetArrayLength() >= 3 && mouth[2].ValueKind == JsonValueKind.Number && mouth[2].TryGetSingle(out var throat) && float.IsFinite(throat))
                remote.Mouth.Throat = Math.Clamp(throat, 0f, 3f);
            float? At(int i) => mouth.GetArrayLength() > i && mouth[i].ValueKind == JsonValueKind.Number && mouth[i].TryGetSingle(out var v) && float.IsFinite(v) ? v : null;
            if(At(3) is { } throatFrom && At(4) is { } throatTo) remote.Mouth.ThroatDepth = (Math.Clamp(throatFrom, 0f, ThroatDeepest), Math.Clamp(throatTo, 0f, ThroatDeepest));
            if(At(5) is { } sucks && At(6) is { } gags && At(7) is { } bjVolume)
                remote.Mouth.Bj = (sucks != 0, gags != 0, Math.Clamp(bjVolume, 0f, 2f), At(8) is { } suck ? Math.Clamp((int)suck, 0, BjSuckNames.Length - 1) : 0, At(9) is { } gag ? Math.Clamp((int)gag, 0, BjGagNames.Length - 1) : 0,
                    At(10) is { } gagVolume ? Math.Clamp(gagVolume, 0f, 2f) : Math.Clamp(bjVolume, 0f, 2f));
            // (their head bobbing / licking by itself - Oral.cs: all nine, or none)
            if(At(11) is { } bob && At(12) is { } bobSpeed && At(13) is { } bobFrom && At(14) is { } bobTo && At(15) is { } lick &&
               At(16) is { } lickSpeed && At(17) is { } lickLength && At(18) is { } tongue && At(19) is { } lickVolume)
                remote.Mouth.Oral = Oral.Clamped((bob != 0, bobSpeed, bobFrom, bobTo, lick != 0, lickSpeed, lickLength, tongue != 0, lickVolume));
            // (how far off the skin their licking mouth keeps - a pussy's, a rimjob's: cm, an older version sends none)
            if(At(20) is { } gapFront && At(21) is { } gapBehind) remote.Mouth.LickGap = (Math.Clamp(gapFront, -20f, 20f), Math.Clamp(gapBehind, -20f, 20f));
        }
        remote.Breasts.Tits = d.TryGetProperty("tj", out var tj) && tj.ValueKind == JsonValueKind.Array && tj.GetArrayLength() >= 2 &&
            tj[0].ValueKind == JsonValueKind.Number && tj[1].ValueKind == JsonValueKind.Number && tj[0].TryGetSingle(out var tjMove) && tj[1].TryGetSingle(out var tjBob) &&
            float.IsFinite(tjMove) && float.IsFinite(tjBob) ? (Math.Clamp(tjMove, 0f, 2f), Math.Clamp(tjBob, 0f, 3f), tj.GetArrayLength() >= 3 && tj[2].ValueKind == JsonValueKind.Number && tj[2].TryGetSingle(out var tjDepth) && float.IsFinite(tjDepth) ? Math.Clamp(tjDepth, -0.1f, 0.04f) : 0f,
            tj.GetArrayLength() >= 4 && tj[3].ValueKind == JsonValueKind.Number && tj[3].TryGetInt32(out var tjMirror) && tjMirror != 0) : null;
        remote.Body.Holes = null;
        remote.Body.Gapes = null;
        remote.Body.BellyFill = d.TryGetProperty("bf", out var bf) && bf.ValueKind == JsonValueKind.Number && bf.TryGetSingle(out var fill) && float.IsFinite(fill) ? Math.Clamp(fill, 0f, 1f) : 0f;
        if(d.TryGetProperty("hg", out var gapes) && gapes.ValueKind == JsonValueKind.Array && gapes.GetArrayLength() == 2 &&
           gapes[0].ValueKind == JsonValueKind.Number && gapes[1].ValueKind == JsonValueKind.Number && gapes[0].TryGetInt32(out var pg) && gapes[1].TryGetInt32(out var bg))
            remote.Body.Gapes = (pg != 0, bg != 0);
        if(d.TryGetProperty("ho", out var ho) && ho.ValueKind == JsonValueKind.Array && ho.GetArrayLength() >= 4 && ho.EnumerateArray().Take(4).All(v => v.ValueKind == JsonValueKind.Number) &&
           ho[1].TryGetSingle(out var pussy) && float.IsFinite(pussy) && ho[3].TryGetSingle(out var butt) && float.IsFinite(butt))
            remote.Body.Holes = (ho[0].TryGetInt32(out var pOn) && pOn != 0, Math.Clamp(pussy, 0f, 2f), ho[2].TryGetInt32(out var bOn) && bOn != 0, Math.Clamp(butt, 0f, 2f));
        remote.Body.BellyDepth = null;
        if(d.TryGetProperty("jgd", out var depth) && depth.ValueKind == JsonValueKind.Array && depth.GetArrayLength() == 2 &&
           depth[0].ValueKind == JsonValueKind.Number && depth[0].TryGetSingle(out var a) && float.IsFinite(a) &&
           depth[1].ValueKind == JsonValueKind.Number && depth[1].TryGetSingle(out var b) && float.IsFinite(b))
            remote.Body.BellyDepth = (Math.Clamp(a, 0f, BellyDeepest), Math.Clamp(b, 0f, BellyDeepest));
    }
}

internal sealed partial class Jiggles {
    internal const float BellyDeepest = 0.6f;   // (m: as deep as the belly's depth settings go)

    /// <summary>Where the belly starts to swell and where it's swollen all the way (m of the shaft in).</summary>
    internal static (float From, float To) BellyDepths(Settings config) {
        var from = Math.Clamp(config.BellyDepthFrom, 0f, BellyDeepest);
        var to = Math.Clamp(config.BellyDepthTo, 0f, BellyDeepest);
        return (from, MathF.Max(to, from + 0.01f));
    }

    /// <summary>A part's strongest setting: the belly to 1000%, the rest to 300%.</summary>
    internal static float JiggleMostOf(int part) => part == JiggleBelly ? 10f : 3f;

    /// <summary>Your own: each part's strength (0: off) - breasts, butt, thighs, belly.</summary>
    internal static float[] JiggleSettings(Settings config) {
        if(config.JiggleStrength is not { Length: 4 }) config.JiggleStrength = new[] { 1f, 1f, 1f, 3f };
        if(config.JiggleOn is not { Length: 4 }) config.JiggleOn = new[] { true, true, true, false };
        var s = new float[4];
        for(var i = 0; i < 4; i++) s[i] = config.JiggleOn[i] ? Math.Clamp(config.JiggleStrength[i], 0f, JiggleMostOf(i)) : 0f;
        return s;
    }

    /// <summary>Whose settings a body jiggles by: yours on you, a pair's on them (as they sent them) - anyone else, yours.</summary>
    private float[] JiggleSettingsOf(nint actor) {
        if(whose.Mine(actor)) return JiggleSettings(whose.Yours());
        return whose.Jiggle(actor) ?? JiggleSettings(whose.Yours());
    }

    /// <summary>From the shaft's bend, every frame it's bent: how far its base is from the opening (m) - one impact each
    /// time that closes right in and turns back; and how deep it is, for the belly.</summary>
    internal void Note(nint from, nint on, int which, float far, float length, float weight, Vector3 thrust, Vector3 holeAt) {
        if(!whose.Yours().Enabled || length < 0.01f || !float.IsFinite(far) || !float.IsFinite(thrust.X)) return;
        var now = clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        if(!jiggleThrusts.TryGetValue((from, on), out var t)) {
            ByAddress.MakeRoom(jiggleThrusts, 32, (from, on));
            jiggleThrusts[(from, on)] = t = new JiggleThrust();
        }
        if(!standIn(from)) JiggleRunOf(from, now).Taken = false;
        var taken = JiggleRunOf(on, now);
        taken.Taken = true;
        // (how deep: as much of the shaft as is past the opening, against how far in the way in goes - all of it in from
        // the start as much as pushed in since)
        // (from where they've set it to start, swelling on to where it's all the way: the one entered's own settings)
        if(which != 2) {
            var (start, full) = whose.Mine(on) ? BellyDepths(whose.Yours()) : whose.BellyDepth(on) ?? BellyDepths(whose.Yours());
            if(full <= start + 0.005f) full = start + 0.01f;
            var deep = Math.Clamp((length - far - start) / (full - start), 0f, 1f) * weight;
            taken.Depth = MathF.Max(taken.Depth, deep);
            toys.Depth(from, on, deep);   // (your toy: how deep - yours, or in you)
        }
        if(weight > 0.5f) toys.Stroke(from, on, which, Math.Clamp(length - far, 0f, length));   // (...and its stroke - the mouth's too)
        if(float.IsNaN(t.FarWas) || MathF.Abs(far - t.FarWas) > 0.5f) { t.FarWas = far; t.Top = far; t.Fastest = 0f; return; }
        var closing = (t.FarWas - far) / dt;
        if(far < t.FarWas) t.Fastest = MathF.Max(t.Fastest, MathF.Min(closing, 3f));
        else if(far > t.FarWas + 0.002f) {
            // (turned back: the deepest it got was the last frame - in far enough, and come in from far enough, it's an impact)
            var deepest = t.FarWas;
            // (the mouth: no impacts - no jiggle, no sound)
            if(which != 2 && weight > 0.5f && deepest < length * 0.75f && t.Top - deepest > 0.015f && t.Fastest > 0.05f && now - t.LastImpact > 0.12) {
                t.LastImpact = now;
                var way = thrust.LengthSquared() > 1e-8f ? Vector3.Normalize(thrust) : Vector3.UnitZ;
                // (the test prop giving: only the one taken reacts - and it's not counted)
                var prop = standIn(from);
                Impact(on, true, way, t.Fastest);
                if(!prop) Impact(from, false, way, t.Fastest);
                Flinch(on, true, way, t.Fastest);
                if(!prop) Flinch(from, false, -way, t.Fastest);
                plaps.Play(on, holeAt, t.Fastest);
                toys.Hit(ToyHit.Plap, from, on, t.Fastest);   // (your toy: the test prop in you too)
                var depth = Math.Clamp(1 - deepest / length, 0, 1);
                voices.Impact(on, from, t.Fastest, depth);
                if(!prop) { tally.Impact(from, on); voices.Impact(from, on, t.Fastest, depth); }
                if(LoggingOn) Log.Debug($"[jiggle] impact {t.Fastest:0.00} m/s at {deepest:0.000} of {length:0.000}");
            }
            // (the mouth: each stroke back out - the sounds of it, and the one giving's moans)
            if(which == 2 && weight > 0.5f && t.Top - deepest > 0.01f && t.Fastest > 0.03f && now - t.LastImpact > 0.18) {
                t.LastImpact = now;
                mouthSounds.Stroke(from, on, t.Fastest, length - deepest);
            }
            t.Top = far;
            t.Fastest = 0f;
        }
        t.Top = MathF.Max(t.Top, far);
        t.FarWas = far;
    }

    private JiggleRun JiggleRunOf(nint actor, double now) {
        if(!jiggleRuns.TryGetValue(actor, out var run)) {
            ByAddress.MakeRoom(jiggleRuns, 32, actor);
            jiggleRuns[actor] = run = new JiggleRun();
        }
        run.Seen = now;
        run.SlapOnly = false;
        return run;
    }

    internal void JiggleFill(nint actor, double now, float fill) {
        if(fill > 0f) JiggleRunOf(actor, now).Fill = fill;
        else if(jiggleRuns.TryGetValue(actor, out var run)) run.Fill = 0f;   // (empty: don't keep it going)
    }

    internal void Buzz(nint actor, double now) => JiggleRunOf(actor, now).Taken = true;

    internal void Tremble(nint actor, Vector3 hips, Vector3 torso, Vector3 head) {
        if(!jiggleRuns.TryGetValue(actor, out var run)) return;
        run.Hips.Kick(hips, Vector3.Zero);
        run.Upper.Kick(torso, head);
    }

    internal void Flinch(nint actor, bool taken, Vector3 way, float speed) {
        if(jiggleRuns.TryGetValue(actor, out var run)) reactions.ReactImpact(actor, run.Hips, run.Upper, taken, way, speed);
    }

    private const float JiggleSlapSpin = 13f;          // (degrees, about: well under a thrust's)

    private JiggleRun JiggleSlapped(nint actor) {
        var now = clock.Elapsed.TotalSeconds;
        if(!jiggleRuns.TryGetValue(actor, out var run)) {
            ByAddress.MakeRoom(jiggleRuns, 32, actor);
            jiggleRuns[actor] = run = new JiggleRun { SlapOnly = true };
        }
        if(run.SlapOnly) run.Seen = now;
        return run;
    }

    private const float HeadSlapDegrees = 8f;          // (about how far it goes: a knock, no more)

    /// <summary>A slap on the head: knocked the way it's pushed there - turned by a hand on the cheek, tipped by one from above - and
    /// back. <paramref name="arm"/>: the spot off the neck; both in the body's own space.</summary>
    internal void HeadSlap(nint actor, Vector3 arm, Vector3 push) {
        var axis = Vector3.Cross(arm, push);
        // (right along the neck: nothing turns - a nod, then)
        if(axis.Length() < .02f) axis += Vector3.UnitX * .04f;
        axis = Vector3.Normalize(axis);
        var speed = HeadSlapDegrees * MathF.PI / 180 * MathF.Sqrt(ReactStiff * .55f) * 1.9f * (1f + .2f * (random.NextSingle() * 2 - 1));
        // (knocked again before it's back: never further and further)
        var run = JiggleSlapped(actor);
        var room = Math.Clamp(1 - run.Upper.Head.Length() / (HeadSlapDegrees * 1.6f * MathF.PI / 180), .25f, 1);
        run.Upper.Kick(axis * speed * .06f, axis * speed * room);
    }

    /// <summary>A slap on a thigh: that one twists round itself and settles, as it does on an impact - only less.
    /// <paramref name="way"/>: which way round (1, -1). <paramref name="share"/>: of a slap right on it.</summary>
    internal void JiggleSlap(nint actor, int side, float way, float share = 1) {
        var run = JiggleSlapped(actor);
        for(var k = 0; k < JiggleSpecs.Length; k++) {
            var spec = JiggleSpecs[k];
            if(spec.Kind != JiggleKind.Thigh || spec.Side < 0 != (side == 0)) continue;
            var part = run.Parts[k];
            var spin = way * share * JiggleSlapSpin * MathF.PI / 180 * 2 * MathF.PI * spec.SpinHz * JiggleStyleOf(actor, spec.Setting).Hz * (1f + .2f * (random.NextSingle() * 2 - 1));
            // (one that hasn't moved yet takes a frame to begin)
            var from = part.On ? part.Head : part.Head + 1;
            for(var j = 0; j < (part.On ? 4 : 3); j++) part.SpinPush[(from + j) % 4] += spin * (part.On ? JiggleSpread[j] : 1 / 3f);
        }
    }

    /// <summary>One impact on a body: every part shoved - the one entered pushed on along the way in (its flesh trails
    /// back), the giver's flesh carried on through. A bit different each time, left and right apart.</summary>
    internal void Impact(nint actor, bool taken, Vector3 way, float speed) {
        if(!jiggleRuns.TryGetValue(actor, out var run)) return;
        var size = MathF.Min(speed * 1.6f, 2f);
        var rootTurn = Root(actor, out _, out var turnNow, out _) ? turnNow : Quaternion.Identity;
        for(var k = 0; k < JiggleSpecs.Length; k++) {
            var spec = JiggleSpecs[k];
            var part = run.Parts[k];
            var shove = speed * 1.6f * spec.Kick * (1f + JiggleRandom * (random.NextSingle() * 2 - 1));
            var dir = taken ? -way : way;
            var off = new Vector3(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1) * JiggleRandom;
            var push = (dir + off) * shove;
            // (breasts: bounced - up, spreading a little to their own side, a touch forward. Shoved along the thrust they'd
            // only be pushed along their own length, and that doesn't swing them)
            if(spec.Kind == JiggleKind.Breast)
                push = Vector3.Transform(new Vector3(-spec.Side * 0.25f, 1f, 0.3f) + off, rootTurn) * shove;
            // (the twist: thighs outward - left one way, right the other; breasts and butt whichever way it falls)
            var sign = spec.Kind == JiggleKind.Thigh ? (spec.Side < 0 ? -1f : 1f) : (random.Next(2) == 0 ? -1f : 1f);
            var w = 2 * MathF.PI * spec.SpinHz * JiggleStyleOf(actor, spec.Setting).Hz;
            var spin = sign * (taken ? spec.SpinTaken : spec.SpinGiven) * MathF.PI / 180 * size * w * (1f + JiggleRandom * (random.NextSingle() * 2 - 1));
            for(var j = 0; j < 4; j++) {
                part.Push[(part.Head + j) % 4] += push * JiggleSpread[j];
                part.SpinPush[(part.Head + j) % 4] += spin * JiggleSpread[j];
            }
        }
        var pw = 2 * MathF.PI * JiggleBellyHz * JiggleStyleOf(actor, JiggleBelly).Hz;
        for(var j = 0; j < 4; j++) run.PulsePush[(run.PulseHead + j) % 4] += MathF.Min(size, 1.5f) * pw * JiggleSpread[j];
    }

    /// <summary>The bone update (after the shaft's bent): every body in a DPS just now - and for a moment after, to settle.</summary>
    internal void ApplyJiggle(ConcurrentQueue<Action> slapsFelt, bool strokesPossible, int carrying, int carried) {
        JiggleFoundLog(carrying, carried);
        while(slapsFelt.TryDequeue(out var felt)) felt();
        if(jiggleRuns.Count == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        List<nint>? gone = null;
        foreach(var (actor, run) in jiggleRuns) {
            if(now - run.Seen > 3.0 || !Presence.Has(actor)) { (gone ??= new()).Add(actor); continue; }
            try { JiggleOne(actor, run, dt); }
            catch(Exception ex) { Log.Warning($"[jiggle] {ex}"); (gone ??= new()).Add(actor); }
            run.Depth = -1f;
        }
        if(gone != null) foreach(var who in gone) jiggleRuns.Remove(who);
        if(jiggleThrusts.Count > 0 && !strokesPossible) jiggleThrusts.Clear();
    }

    private unsafe void JiggleOne(nint actor, JiggleRun run, float dt) {
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
        if((CameraPosition(out var camera) && Vector3.Distance(camera, rootAt) >= looseWithin) || OffScreen(actor)) {
            // (the knocks it takes meanwhile dropped - they piled up, and all of them hit at once when it was seen again)
            foreach(var p in run.Parts) { p.On = false; Array.Clear(p.Push); Array.Clear(p.SpinPush); }
            Array.Clear(run.PulsePush);
            run.Pulse = run.PulseSpeed = 0f;
            run.Upper.Reset(); run.Hips.Reset();
            return;
        }
        if(!run.SlapOnly || run.Upper.Active) reactions.ReactOne(actor, run.Hips, run.Upper, dt);
        var settings = JiggleSettingsOf(actor);
        var size = MathF.Max(rootScale.Y, 0.01f);
        var undo = Quaternion.Inverse(rootTurn);
        for(var k = 0; k < JiggleSpecs.Length; k++) {
            var spec = JiggleSpecs[k];
            var part = run.Parts[k];
            var style = JiggleStyleOf(actor, spec.Setting);
            var strength = settings[spec.Setting] * (run.Taken ? spec.StrengthTaken : spec.StrengthGiven) * style.Amp;
            // (this frame's shove, taken off the queue whatever happens)
            var push = part.Push[part.Head];
            var spinPush = part.SpinPush[part.Head];
            part.Push[part.Head] = Vector3.Zero;
            part.SpinPush[part.Head] = 0f;
            part.Head = (part.Head + 1) % 4;
            if(strength <= 0.001f || run.SlapOnly && spec.Kind != JiggleKind.Thigh) { part.On = false; continue; }
            if(!CachedAnyBone(actor, spec.Bone, out var pose, out var index) || pose == null || pose->ModelInSync == 0) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = JiggleStart(pose, index, *bone);
            var at = ToVector(start.Translation);
            // which way the part goes off its bone (model): a thigh down to the knee, breasts forward, the butt back
            Vector3 dir;
            if(spec.Kind == JiggleKind.Thigh) {
                if(!CachedAnyBone(actor, spec.Side < 0 ? "j_asi_b_l" : "j_asi_b_r", out var kneePose, out var knee) || kneePose != pose) continue;
                var kneeBone = BoneAt(pose, knee, hkaPose.PropagateOrNot.DontPropagate);
                if(kneeBone == null) continue;
                dir = SafeNormal(ToVector(kneeBone->Translation) - at, -Vector3.UnitY);
            } else dir = spec.Kind == JiggleKind.Breast ? Vector3.UnitZ : -Vector3.UnitZ;
            var dirWorld = Vector3.Transform(dir, rootTurn);
            var tipWorld = rootAt + Vector3.Transform(at * rootScale, rootTurn) + dirWorld * spec.Tip * size;
            if(!part.On || Vector3.Distance(part.TipWas, tipWorld) > 0.5f || !float.IsFinite(part.Lag.X + part.LagSpeed.X + part.Spin + part.SpinSpeed)) {
                if(LoggingOn && part.On) JiggleLog(actor, spec, FormattableString.Invariant($"started over (its tip moved {Vector3.Distance(part.TipWas, tipWorld) * 100:0} cm in a frame, or went bad) - was {part.ShownAngle:0} deg / {part.ShownSlide * 100:0.0} cm off"));
                part.ShownAngle = part.ShownSlide = part.ShownDelta = 0f;
                part.On = true; part.Lag = part.LagSpeed = part.TipSpeed = Vector3.Zero; part.Spin = part.SpinSpeed = 0f; part.TipWas = tipWorld;
                continue;
            }
            // the weight: trailing its tip on a spring - what the tip speeds up or slows down by is what swings it
            var tipSpeed = (tipWorld - part.TipWas) / dt;
            var tipPush = tipSpeed - part.TipSpeed;
            var tipPushRaw = tipPush.Length();
            if(tipPush.Length() > 3f) tipPush = Vector3.Normalize(tipPush) * 3f;
            part.TipWas = tipWorld;
            part.TipSpeed = tipSpeed;
            part.LagSpeed += push - tipPush;
            var w = 2 * MathF.PI * spec.Hz * style.Hz;
            var sw = 2 * MathF.PI * spec.SpinHz * style.Hz;
            var damp = Math.Clamp(spec.Damp * style.Damp, 0.05f, 0.95f);
            part.SpinSpeed += spinPush;
            const int steps = 2;
            var h = dt / steps;
            for(var n = 0; n < steps; n++) {
                part.LagSpeed += (-w * w * part.Lag - 2 * damp * w * part.LagSpeed) * h;
                part.Lag += part.LagSpeed * h;
                part.SpinSpeed += (-sw * sw * part.Spin - 2 * damp * sw * part.SpinSpeed) * h;
                part.Spin += part.SpinSpeed * h;
            }
            var mostLag = spec.Tip * size * 3f;
            var lagWas = part.Lag.Length();
            if(part.Lag.Length() > mostLag) part.Lag = Vector3.Normalize(part.Lag) * mostLag;
            // the lag as the part's own movement (model), rounded off near its most, then made as big as its strength
            var lag = Vector3.Transform(part.Lag, undo) / size * spec.Use;
            var spinMost = MathF.Max(spec.SpinTaken, spec.SpinGiven) * 1.5f * MathF.PI / 180;
            var spin = spinMost * MathF.Tanh(part.Spin / spinMost) * strength;
            var result = start;
            var turn = TurnOf(start);
            var moved = at;
            if(spec.Kind == JiggleKind.Butt) {
                var slide = BoneSpring.SoftLimit(lag, spec.Most) * strength;
                moved = at + slide;
                var axis = Vector3.Cross(dir, slide);
                if(axis.LengthSquared() > 1e-10f) turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), slide.Length() / spec.Most * JiggleButtTilt * MathF.PI / 180) * turn);
            } else if(spec.Kind == JiggleKind.Breast) {
                // (tipped toward the weight: how far it's off sideways against how far along the bone it hangs - a thigh
                // isn't: it only twists round itself)
                var side = lag - dir * Vector3.Dot(lag, dir);
                var off = side.Length();
                var axis = Vector3.Cross(dir, side);
                if(off > 1e-6f && axis.LengthSquared() > 1e-12f) {
                    var most = spec.Most * MathF.PI / 180;
                    var angle = most * MathF.Tanh(MathF.Atan2(off, spec.Tip) / most) * strength;
                    turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle) * turn);
                }
            }
            if(MathF.Abs(spin) > 1e-5f) turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(dir, spin) * turn);
            if(!float.IsFinite(turn.W + turn.X + moved.X + moved.Y + moved.Z)) continue;
            if(LoggingOn) {
                // (debug: a snap - drawn this frame much further off from last frame than the frames before moved)
                var startTurn = TurnOf(start);
                var shownAngle = 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(turn), Quaternion.Normalize(startTurn))), 0f, 1f)) * 180f / MathF.PI;
                var shownSlide = Vector3.Distance(moved, at);
                var change = MathF.Abs(shownAngle - part.ShownAngle) + MathF.Abs(shownSlide - part.ShownSlide) * 400f;   // (1 cm counted as 4 degrees)
                if(change > 6f && change > part.ShownDelta * 3f) {
                    var frozen = jiggleWritten.TryGetValue(pose, index, out var lastW) && lastW.Valid && Near(*bone, lastW.Result);
                    JiggleLog(actor, spec, FormattableString.Invariant(
                        $"snapped {part.ShownAngle:0}->{shownAngle:0} deg, {part.ShownSlide * 100:0.0}->{shownSlide * 100:0.0} cm (frame before changed {part.ShownDelta:0.0}); strength {strength:0.00}; tip kick {tipPushRaw:0.00} m/s{(tipPushRaw > 3f ? " (cut to 3)" : "")}, impact shove {push.Length():0.00}, spin shove {spinPush:0.00}; lag {lagWas * 100:0.0} cm{(lagWas > mostLag ? $" (held at {mostLag * 100:0.0})" : "")}; spin {part.Spin * 180 / MathF.PI:0} deg; animation {(frozen ? "frozen (our last frame kept)" : "fresh")}; dt {dt * 1000:0} ms (real {lastDt * 1000:0}); taken {run.Taken}"));
                }
                part.ShownDelta = change;
                part.ShownAngle = shownAngle;
                part.ShownSlide = shownSlide;
            }
            result.Translation.X = moved.X; result.Translation.Y = moved.Y; result.Translation.Z = moved.Z;
            result.Rotation.X = turn.X; result.Rotation.Y = turn.Y; result.Rotation.Z = turn.Z; result.Rotation.W = turn.W;
            // (only the bone itself: what hangs on it - a thigh's knee, calf and foot - stays where the animation has it;
            // a breast's: carried along, turned round it)
            JiggleWrite(actor, pose, index, bone, start, result);
            if(spec.Kind == JiggleKind.Breast) {
                var carry = Quaternion.Normalize(turn * Quaternion.Inverse(TurnOf(start)));
                foreach(var c in JiggleBelow(pose, index)) {
                    var child = BoneAt(pose, c, hkaPose.PropagateOrNot.DontPropagate);
                    if(child == null) continue;
                    var childStart = JiggleStart(pose, c, *child);
                    var childResult = childStart;
                    var childAt = at + Vector3.Transform(ToVector(childStart.Translation) - at, carry);
                    var childTurn = Quaternion.Normalize(carry * TurnOf(childStart));
                    if(!float.IsFinite(childAt.X + childAt.Y + childAt.Z + childTurn.W)) continue;
                    childResult.Translation.X = childAt.X; childResult.Translation.Y = childAt.Y; childResult.Translation.Z = childAt.Z;
                    childResult.Rotation.X = childTurn.X; childResult.Rotation.Y = childTurn.Y; childResult.Rotation.Z = childTurn.Z; childResult.Rotation.W = childTurn.W;
                    JiggleWrite(actor, pose, c, child, childStart, childResult);
                }
            }
        }
        JiggleBellyOne(actor, run, settings[JiggleBelly], dt);
    }

    /// <summary>The belly: the lower spine made wider - forward, and 60% of that to the sides, none along it. Only what's
    /// weighted to that bone swells: the chest and all above are where they were.</summary>
    private unsafe void JiggleBellyOne(nint actor, JiggleRun run, float setting, float dt) {
        var pulse = run.PulsePush[run.PulseHead];
        run.PulsePush[run.PulseHead] = 0f;
        run.PulseHead = (run.PulseHead + 1) % 4;
        // (deep: swells quickly going in, held while in, goes down more slowly coming out - never below normal)
        var depth = run.Depth >= 0f ? run.Depth : 0f;
        var byBone = bulgeBone(actor);   // (BellyBone.cs)
        var rate = depth > run.Swell ? byBone ? BulgeSwells : 10f : byBone ? BulgeSinks : 4f;
        run.Swell += (depth - run.Swell) * (1 - MathF.Exp(-dt * rate));
        run.PulseSpeed += pulse;
        var bellyStyle = JiggleStyleOf(actor, JiggleBelly);
        var w = 2 * MathF.PI * JiggleBellyHz * bellyStyle.Hz;
        // (in short steps: a stiff one gone through a slow frame in one step swung further each time instead of settling)
        var steps = Math.Max(1, (int)MathF.Ceiling(dt * 120f));
        var stepDt = dt / steps;
        for(var n = 0; n < steps; n++) {
            run.PulseSpeed += (-w * w * run.Pulse - 2 * Math.Clamp(JiggleBellyDamp * bellyStyle.Damp, 0.05f, 0.95f) * w * run.PulseSpeed) * stepDt;
            run.Pulse += run.PulseSpeed * stepDt;
        }
        if(!float.IsFinite(run.Pulse + run.PulseSpeed + run.Swell)) { run.Pulse = run.PulseSpeed = run.Swell = 0f; }
        // (only the one being entered: nothing's inside the giver to swell them)
        var amount = 0f;
        if(setting > 0.001f && run.Taken) amount = MathF.Max(run.Swell + run.Pulse * 0.25f, 0f) * JiggleBellyTaken * JiggleBellyMost * setting;
        if(!float.IsFinite(amount)) amount = 0f;
        // (forward as far as it's set; to the sides never past what 300% gives)
        var across = MathF.Min(amount * 0.6f, JiggleBellyAcross);
        // (full of it: more on top - and a little more to the sides)
        var fill = Math.Clamp(run.Fill, 0f, 1f);
        if(fill > 0f) { amount += fill * Bellies.BellyFillMost * (1f + run.Pulse * 0.1f); across += fill * Bellies.BellyFillMost * 0.45f; }
        if(amount < 1e-4f || !float.IsFinite(amount)) return;
        amount = MathF.Min(amount, 6f);
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(actor);
        if(byBone && BellyByBone(actor, body, pose, amount)) return;
        int spine = BoneIndex(body, pose, "j_sebo_a"), next = BoneIndex(body, pose, "j_sebo_b");
        if(spine < 0 || next < 0) return;
        var bone = BoneAt(pose, spine, hkaPose.PropagateOrNot.DontPropagate);
        var above = BoneAt(pose, next, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null || above == null) return;
        var start = JiggleStart(pose, spine, *bone);
        // (which of the bone's own axes is forward, which runs up the spine - the third one is across: as the skeleton
        // stands at rest, not as posed now - lying back or bent over, the belly's still the same side of the bone)
        var rest = RestTransform(pose, spine);
        var restAbove = RestTransform(pose, next);
        var back = Quaternion.Inverse(rest.Turn);
        var forward = Vector3.Abs(Vector3.Transform(Vector3.UnitZ, back));
        var up = Vector3.Abs(Vector3.Transform(SafeNormal(restAbove.At - rest.At, Vector3.UnitY), back));
        var f = forward.X >= forward.Y && forward.X >= forward.Z ? 0 : forward.Y >= forward.Z ? 1 : 2;
        var u = up.X >= up.Y && up.X >= up.Z ? 0 : up.Y >= up.Z ? 1 : 2;
        if(f == u) return;
        var grow = new float[] { 1f + across, 1f + across, 1f + across };
        grow[f] = 1f + amount;
        grow[u] = 1f;
        var result = start;
        result.Scale.X *= grow[0]; result.Scale.Y *= grow[1]; result.Scale.Z *= grow[2];
        JiggleWrite(actor, pose, spine, bone, start, result);
    }

    /// <summary>Where to start a part from: the bone as the game has it - or, if it wasn't posed again since we moved it,
    /// what it was before that.</summary>
    private DateTime jiggleLoggedAt;
    private int jiggleLogged;

    /// <summary>Debug: one line about a part (a few a second at most), with its style.</summary>
    private void JiggleLog(nint actor, JiggleSpec spec, string what) {
        var now = DateTime.UtcNow;
        if((now - jiggleLoggedAt).TotalSeconds > 1) { jiggleLoggedAt = now; jiggleLogged = 0; }
        if(SelfActor()?.Address != actor) return;   // (yours only: a crowd's filled the log - and took time doing it)
        if(jiggleLogged++ >= 10) return;
        var who = SelfActor() is { } self && self.Address == actor ? "you" : "them";
        Log.Trace("jiggle", $"{new OurText(who)}, {new OurText(spec.Bone)} ({new OurText(JiggleStyleNames[JiggleStyleIndex(actor, spec.Setting)])}): {new OurText(what)}");
    }

    /// <summary>Every bone hanging off this one (not it) - kept, a skeleton's.</summary>
    private unsafe int[] JiggleBelow(hkaPose* pose, int root) {
        var kept = Skeletons.Of(pose).Below;
        if(kept.TryGetValue(root, out var cached)) return cached;
        var parents = pose->Skeleton->ParentIndices;
        var count = Math.Min(parents.Length, pose->ModelPose.Length);
        var list = new List<int>();
        var inTree = new HashSet<int> { root };
        for(var i = root + 1; i < count; i++)
            if(inTree.Contains(parents[i])) { inTree.Add(i); list.Add(i); }
        return kept[root] = list.ToArray();
    }

    private unsafe hkQsTransformf JiggleStart(hkaPose* pose, int index, hkQsTransformf current) =>
        jiggleWritten.TryGetValue(pose, index, out var last) && last.Valid && Near(current, last.Result) ? last.Base : current;

    private unsafe void JiggleWrite(nint actor, hkaPose* pose, int index, hkQsTransformf* bone, hkQsTransformf start, hkQsTransformf result) {
        *bone = result;
        var written = new Written { Valid = true, Base = start, Result = result };
        jiggleWritten[pose, index] = written;
        // (noted too where the body's own parts and the hands, carry, kiss and the rest look before they start from a
        // bone - StartOf - so a bone the game didn't animate again isn't taken by them for a new pose: the main skeleton's)
        if(pose != Pose(actor, out _)) return;
        if(bodies.TryGetValue(actor, out var body)) body.Jiggled[index] = written;
        if(handBodies.TryGetValue(actor, out var hands)) hands.Jiggled[index] = written;
    }

    private int jiggleFoundAll, jiggleMissedAll, jiggleFoundFrames, jiggleFrames;
    private double jiggleFoundSaidAt;

    /// <summary>(Debug) every few seconds: how often the jiggle's own change was found again on a bone it hadn't been
    /// animated again under - and how often only that told it from a new pose.</summary>
    private void JiggleFoundLog(int carrying, int carried) {
        var (found, missed) = TakeJiggleCounts();
        if(LoggingOn) {
            jiggleFoundAll += found;
            jiggleMissedAll += missed;
            jiggleFrames++;
            if(found > 0) jiggleFoundFrames++;
            var now = clock.Elapsed.TotalSeconds;
            if(now - jiggleFoundSaidAt > 3) {
                if(jiggleFoundAll > 0)
                    Log.Trace("jiggle", $"its own change found again under {jiggleFoundAll} bones in {jiggleFoundFrames} of {jiggleFrames} frames (not animated again) - {jiggleMissedAll} of them would have been taken for a new pose; carrying {carrying}, carried {carried}");
                jiggleFoundAll = jiggleMissedAll = jiggleFoundFrames = jiggleFrames = 0;
                jiggleFoundSaidAt = now;
            }
        }
    }
}

internal sealed partial class Rig {
    internal readonly Dictionary<int, int[]> Below = new();                 // (every bone hanging off one, not it: JiggleBelow)
}
