using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// What's in a glass: any colours, and what they make together. Drinks colour light by what they take out of it, so that's what is
// added up - ten bands of it, not red, green and blue. Blue into yellow is green; an average of the two is grey.
internal sealed class RpMix {
    internal const int Bands = 10;
    /// <summary>What someone picks: how a full glass of it looks (sRGB, 0 to 1), how cloudy (0 water, 1 milk), how fizzy, how many drinks a
    /// full glass of it counts as, and whether it sinks (syrup, 1) or floats (cream, spirits, -1).</summary>
    internal readonly record struct Drink(Vector3 Colour, float Cloud = 0, float Fizz = 0, float Drinks = 1, float Heavy = 0);

    // seven smooth curves any colour's made of (white, cyan, magenta, yellow, red, green, blue), and back
    private static readonly float[][] Curves = {
        /* W */ new[] { 1.0000f, 1.0000f, 1.0000f, 1.0000f, 0.9999f, 0.9998f, 1.0000f, 1.0000f, 1.0000f, 1.0000f },
        /* C */ new[] { 0.8825f, 1.0000f, 1.0000f, 1.0000f, 1.0000f, 1.0000f, 0.5056f, 0.0040f, 0.0040f, 0.0040f },
        /* M */ new[] { 1.0000f, 1.0000f, 0.8553f, 0.0081f, 0.0040f, 0.0040f, 0.5910f, 1.0000f, 1.0000f, 1.0000f },
        /* Y */ new[] { 0.0040f, 0.0040f, 0.2367f, 0.8206f, 1.0000f, 1.0000f, 1.0000f, 0.8998f, 0.8636f, 0.8630f },
        /* R */ new[] { 0.1041f, 0.0040f, 0.0040f, 0.0040f, 0.0040f, 0.0040f, 0.4906f, 1.0000f, 1.0000f, 1.0000f },
        /* G */ new[] { 0.0040f, 0.0040f, 0.1369f, 0.9860f, 1.0000f, 1.0000f, 0.4006f, 0.0040f, 0.0040f, 0.0040f },
        /* B */ new[] { 1.0000f, 1.0000f, 0.7572f, 0.1654f, 0.0040f, 0.0040f, 0.0040f, 0.0931f, 0.1266f, 0.1268f },
    };
    private static readonly float[][] Seen = {
        new[] { 0.0148f, 0.0095f, -0.0883f, -0.2014f, -0.1884f, 0.1700f, 0.5647f, 0.5160f, 0.1789f, 0.0243f },
        new[] { -0.0230f, -0.0467f, 0.0437f, 0.2248f, 0.4057f, 0.3242f, 0.1066f, -0.0216f, -0.0135f, 0.0000f },
        new[] { 0.2049f, 0.5531f, 0.3117f, 0.0444f, -0.0361f, -0.0431f, -0.0248f, -0.0078f, -0.0019f, -0.0005f },
    };
    private const float Least = .002f;

    private static float Lin(float c) => c <= .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);
    private static float Out(float c) => c <= .0031308f ? 12.92f * MathF.Max(c, 0) : 1.055f * MathF.Pow(c, 1 / 2.4f) - .055f;
    internal static Vector3 Linear(Vector3 s) => new(Lin(s.X), Lin(s.Y), Lin(s.Z));
    internal static Vector3 Srgb(Vector3 l) => new(Out(MathF.Min(l.X, 1)), Out(MathF.Min(l.Y, 1)), Out(MathF.Min(l.Z, 1)));

    private static void Curve(Vector3 c, Span<float> to) {
        c = Vector3.Clamp(Linear(c), Vector3.Zero, Vector3.One);
        float r = c.X, g = c.Y, b = c.Z, w = MathF.Min(r, MathF.Min(g, b)); r -= w; g -= w; b -= w;
        float cy = r <= 0 ? MathF.Min(g, b) : 0, ma = g <= 0 && r > 0 ? MathF.Min(r, b) : 0, ye = b <= 0 && r > 0 && g > 0 ? MathF.Min(r, g) : 0;
        r -= ma + ye; g -= cy + ye; b -= cy + ma;
        for(var i = 0; i < Bands; i++) to[i] = Math.Clamp(w * Curves[0][i] + cy * Curves[1][i] + ma * Curves[2][i] + ye * Curves[3][i] + r * Curves[4][i] + g * Curves[5][i] + b * Curves[6][i], Least, 1);
    }
    /// <summary>What a band of light's left with. takes: how much is taken out of it; cloud: how much comes back off the bits floating in it.</summary>
    private static float Left(float takes, float cloud) {
        var through = MathF.Exp(-takes);
        if(cloud <= .002f) return through;
        var q = takes / (3 * cloud);
        var back = 1 + q - MathF.Sqrt(q * q + 2 * q);                      // (Kubelka and Munk: a paint too thick to see through)
        return through + (back - through) * (1 - MathF.Exp(-4 * cloud));
    }

    // ---- the glass: up to four drinks in it, the lowest first, and how far they've run together
    // (Strong, Vivid, Bright: how much of a colour what went in there had - the first the weight of the other two)
    /// <summary>Optical absorption spectrum, volume, cloudiness, fizz, and alcohol weight for one liquid layer in a glass.</summary>
    private struct Part { public float Ml, Cloud, Fizz, Drinks, Heavy, Strong, Vivid, Bright; public float[] Takes; }
    private readonly List<Part> parts = new();
    internal float Ml { get; private set; }
    /// <summary>0: in layers, 1: all one.</summary>
    internal float Stirred { get; private set; } = 1;
    internal int Layers => parts.Count;
    /// <summary>Nicer than real: a mix keeps at least so much of the colour that went in. 0: as it'd really be (three or four go brown).</summary>
    internal float Pretty = .65f;

    private static Part Of(in Drink d, float ml) {
        Span<float> see = stackalloc float[Bands]; Curve(d.Colour, see);
        var p = new Part { Ml = ml, Cloud = Math.Clamp(d.Cloud, 0, 1), Fizz = d.Fizz, Drinks = d.Drinks, Heavy = d.Heavy, Takes = new float[Bands] };
        for(var i = 0; i < Bands; i++) {
            float lo = 0, hi = p.Cloud > .002f ? 60 : 7;
            for(var k = 0; k < 30; k++) { var m = (lo + hi) / 2; if(Left(m, p.Cloud) > see[i]) lo = m; else hi = m; }
            p.Takes[i] = (lo + hi) / 2;
        }
        // (a strong colour counts for more than water does)
        foreach(var v in p.Takes) p.Strong += MathF.Min(v, 3) / Bands;
        p.Strong += .15f;
        var lab = Lab(Look(p)); p.Vivid = p.Strong * MathF.Sqrt(lab.Y * lab.Y + lab.Z * lab.Z); p.Bright = p.Strong * lab.X;
        return p;
    }
    /// <summary>So much of it altogether, as it's mixed (filled up again).</summary>
    internal void Be(float ml) { if(Ml <= 0) return; var by = ml / Ml; for(var i = 0; i < parts.Count; i++) { var p = parts[i]; p.Ml *= by; parts[i] = p; } Ml = ml; }
    internal void Clear() { parts.Clear(); Ml = 0; Stirred = 1; }
    internal static RpMix Full(in Drink d, float ml) { var g = new RpMix(); g.parts.Add(Of(d, ml)); g.Ml = ml; return g; }

    /// <summary>Some of it poured in. hard: 0 let down the side, over a spoon - it stays a layer; 1 straight in from high up.</summary>
    internal void Pour(in Drink d, float ml, float hard) { if(ml > 0) Pour(Of(d, ml), ml, hard); }
    /// <summary>Out of another glass, whatever's in that.</summary>
    internal void PourFrom(RpMix from, float ml, float hard) {
        ml = MathF.Min(ml, from.Ml); if(ml <= 0) return;
        var p = from.At(1, .25f); p.Ml = ml;                              // (off the top of it)
        from.Take(ml); Pour(p, ml, hard);
    }
    private void Pour(Part p, float ml, float hard) {
        var was = Ml; Ml += ml;
        var same = -1;
        for(var i = 0; i < parts.Count; i++) if(Same(parts[i], p)) same = i;
        if(same >= 0) parts[same] = Both(parts[same], p);
        else {
            // (run together already: what was in it's one drink now, and this comes to it)
            if(Stirred > .92f && parts.Count > 1) { var one = At(.5f, 9); one.Ml = was; parts.Clear(); parts.Add(one); }
            var at = parts.Count; while(at > 0 && parts[at - 1].Heavy < p.Heavy) at--;
            if(was <= 0 || parts.Count == 1 && Stirred >= .92f) Stirred = 0;
            parts.Insert(at, p);
            if(parts.Count > 4) { Stirred = 1; }
        }
        if(was > 0) Stir(Math.Clamp(hard, 0, 1) * 2.6f * ml / Ml);
        if(parts.Count > 4) { var one = At(.5f, 9); one.Ml = Ml; parts.Clear(); parts.Add(one); }
    }
    private static Part Both(in Part a, in Part b) {
        float all = a.Ml + b.Ml, k = b.Ml / all; static float M(float x, float y, float k) => x + (y - x) * k;
        var o = new Part { Ml = all, Cloud = M(a.Cloud, b.Cloud, k), Fizz = M(a.Fizz, b.Fizz, k), Drinks = M(a.Drinks, b.Drinks, k), Heavy = M(a.Heavy, b.Heavy, k), Strong = M(a.Strong, b.Strong, k), Vivid = M(a.Vivid, b.Vivid, k), Bright = M(a.Bright, b.Bright, k), Takes = new float[Bands] };
        for(var i = 0; i < Bands; i++) o.Takes[i] = M(a.Takes[i], b.Takes[i], k);
        return o;
    }
    private static bool Same(in Part a, in Part b) { if(MathF.Abs(a.Cloud - b.Cloud) > .05f) return false; for(var i = 0; i < Bands; i++) if(MathF.Abs(MathF.Exp(-a.Takes[i]) - MathF.Exp(-b.Takes[i])) > .03f) return false; return true; }
    /// <summary>Moved about: a stir 1.5, a swirl .5, a sip .08, a drunk hand .02 a second.</summary>
    internal void Stir(float much) => Stirred = 1 - (1 - Stirred) * MathF.Exp(-much);
    /// <summary>Left standing they run together by themselves: half way in about four minutes.</summary>
    internal void Step(float dt) { if(parts.Count > 1) Stir(dt / 350); }

    /// <summary>Drunk, or poured out: off the top.</summary>
    internal void Take(float ml) {
        ml = MathF.Min(ml, Ml);
        // (as far as it's one, all of them alike; the rest from the highest down)
        var alike = ml * Stirred; var top = ml - alike;
        for(var i = 0; i < parts.Count; i++) { var p = parts[i]; p.Ml -= alike * p.Ml / MathF.Max(Ml, 1e-6f); parts[i] = p; }
        for(var i = parts.Count - 1; i >= 0 && top > 1e-5f; i--) { var p = parts[i]; var t = MathF.Min(top, p.Ml); p.Ml -= t; top -= t; parts[i] = p; }
        parts.RemoveAll(p => p.Ml < .05f);
        Ml = 0; foreach(var p in parts) Ml += p.Ml;
        if(parts.Count < 2) Stirred = 1;
        if(Ml < .05f) Clear();
    }

    /// <summary>What's at a height in it (0 the bottom to 1 the top, by how much is under it), over a stretch that wide either way.</summary>
    private Part At(float up, float wide) {
        var all = new Part { Takes = new float[Bands] };
        float low = 0, sum = 0; var free = 1 - Stirred;
        var soft = .012f + .55f * Stirred;                                // (the edge between two, wider as they run together)
        for(var i = 0; i < parts.Count; i++) {
            var p = parts[i]; var share = p.Ml / MathF.Max(Ml, 1e-6f); var high = low + share;
            float here;
            if(wide >= 9) here = share;
            else {
                static float S(float x) => 1 / (1 + MathF.Exp(-Math.Clamp(x, -30, 30)));
                var k = MathF.Max(soft, wide) / 2.2f;
                here = (i == parts.Count - 1 ? 1 : S((high - up) / k)) - (i == 0 ? 0 : S((low - up) / k));
                here = here * free + share * Stirred;
            }
            low = high; if(here <= 0) continue; sum += here;
            for(var b = 0; b < Bands; b++) all.Takes[b] += here * p.Takes[b];
            all.Cloud += here * p.Cloud; all.Fizz += here * p.Fizz; all.Drinks += here * p.Drinks; all.Heavy += here * p.Heavy; all.Strong += here * p.Strong; all.Vivid += here * p.Vivid; all.Bright += here * p.Bright;
        }
        if(sum <= 0) return all;
        for(var b = 0; b < Bands; b++) all.Takes[b] /= sum;
        all.Cloud /= sum; all.Fizz /= sum; all.Drinks /= sum; all.Heavy /= sum; all.Strong /= sum; all.Vivid /= sum; all.Bright /= sum; all.Ml = Ml;
        return all;
    }
    private static Vector3 Look(in Part p) { Vector3 c = default; for(var i = 0; i < Bands; i++) { var l = Left(p.Takes[i], p.Cloud); c += l * new Vector3(Seen[0][i], Seen[1][i], Seen[2][i]); } return Vector3.Clamp(c, Vector3.Zero, Vector3.One); }

    /// <summary>How it looks there (sRGB).</summary>
    internal Vector3 Colour(float up = 1) {
        if(parts.Count == 0) return Vector3.One;
        var p = At(up, 0); var real = Look(p);
        if(Pretty <= 0) return Srgb(real);
        // what went in there, and how strong its colours were: the mix may lose some, not all
        var lab = Lab(real); float want = p.Vivid / p.Strong, light = p.Bright / p.Strong;
        var has = MathF.Sqrt(lab.Y * lab.Y + lab.Z * lab.Z);
        var c = has + Pretty * MathF.Max(0, want * .82f - has) * Math.Clamp(has / .025f, 0, 1);   // (what's come out grey stays grey: there's no colour to bring back)
        var up2 = lab.X + Pretty * MathF.Max(0, light - .10f - lab.X);
        return Srgb(Vector3.Clamp(UnLab(new(up2, has > 1e-5f ? lab.Y * c / has : 0, has > 1e-5f ? lab.Z * c / has : 0)), Vector3.Zero, Vector3.One));
    }
    internal float Cloud(float up = 1) => parts.Count == 0 ? 0 : At(up, 0).Cloud;
    internal float Fizz => parts.Count == 0 ? 0 : At(.5f, 9).Fizz;
    /// <summary>How many drinks a full glass of what's at the top counts as.</summary>
    internal float Drinks => parts.Count == 0 ? 0 : At(1, 0).Drinks;

    // ---- told to a pair: each layer, the lowest first (ml, its colour, how cloudy, fizzy, heavy), and how far they've run together
    internal string Tell() {
        var text = new System.Text.StringBuilder(FormattableString.Invariant($"{Stirred:0.#}"));
        foreach(var p in parts) { var c = Srgb(Look(p)); static int B(float v) => (int)MathF.Round(255 * Math.Clamp(v, 0, 1)); text.Append(FormattableString.Invariant($"/{p.Ml:0}.{B(c.X):x2}{B(c.Y):x2}{B(c.Z):x2}.{p.Cloud * 100:0}.{p.Fizz * 100:0}.{p.Heavy * 100:0}")); }
        return text.ToString();
    }
    internal static RpMix? Told(string said) {
        var all = said.Split('/');
        var by = System.Globalization.CultureInfo.InvariantCulture;
        if(all.Length is < 3 or > 5 || !float.TryParse(all[0], System.Globalization.NumberStyles.Float, by, out var stirred) || !float.IsFinite(stirred)) return null;
        var mix = new RpMix();
        for(var i = 1; i < all.Length; i++) {
            var w = all[i].Split('.');
            if(w.Length != 5 || w[1].Length != 6 || !int.TryParse(w[0], out var ml) || ml is < 1 or > 5000 || !int.TryParse(w[1], System.Globalization.NumberStyles.HexNumber, by, out var c) || !int.TryParse(w[2], out var cloud) || !int.TryParse(w[3], out var fizz) || !int.TryParse(w[4], out var heavy)) return null;
            mix.parts.Add(Of(new Drink(new Vector3(c >> 16 & 255, c >> 8 & 255, c & 255) / 255f, Math.Clamp(cloud, 0, 100) / 100f, Math.Clamp(fizz, 0, 100) / 100f, 1, Math.Clamp(heavy, -100, 100) / 100f), ml));
            mix.Ml += ml;
        }
        mix.Stirred = Math.Clamp(stirred, 0, 1);
        return mix;
    }

    // (Ottosson's OKLab: even steps of it look even)
    internal static Vector3 Lab(Vector3 c) {
        float l = MathF.Cbrt(.4122214708f * c.X + .5363325363f * c.Y + .0514459929f * c.Z), m = MathF.Cbrt(.2119034982f * c.X + .6806995451f * c.Y + .1073969566f * c.Z), s = MathF.Cbrt(.0883024619f * c.X + .2817188376f * c.Y + .6299787005f * c.Z);
        return new(.2104542553f * l + .7936177850f * m - .0040720468f * s, 1.9779984951f * l - 2.4285922050f * m + .4505937099f * s, .0259040371f * l + .7827717662f * m - .8086757660f * s);
    }
    private static Vector3 UnLab(Vector3 c) {
        float l = c.X + .3963377774f * c.Y + .2158037573f * c.Z, m = c.X - .1055613458f * c.Y - .0638541728f * c.Z, s = c.X - .0894841775f * c.Y - 1.2914855480f * c.Z;
        l = l * l * l; m = m * m * m; s = s * s * s;
        return new(4.0767416621f * l - 3.3077115913f * m + .2309699292f * s, -1.2684380046f * l + 2.6097574011f * m - .3413193965f * s, -.0041960863f * l - .7034186147f * m + 1.7076147010f * s);
    }

    /// <summary>The rows of a glass's colour table, the lowest first: how high each is, by how much is under it when full. What the liquid's painted with.</summary>
    internal void Rows(ReadOnlySpan<float> heights, float full, Span<Vector3> to) { for(var i = 0; i < to.Length; i++) to[i] = Linear(Colour(Math.Clamp(heights[i] * full / MathF.Max(Ml, 1e-3f), 0, 1))); }
}
