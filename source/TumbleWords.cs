using System;
using System.Numerics;
using System.Text;

namespace GrabbySlappy;

// How something lies and how it was thrown, in letters: 7 for which way round it lies, 31 for how it set off. Said once a throw.
internal static class TumbleWords {
    private const string Abc = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
    internal const int Turned = 7, Thrown = 31;
    private static void Put(StringBuilder to, long bits, int letters) { for(var i = 0; i < letters; i++) { to.Append(Abc[(int)(bits & 63)]); bits >>= 6; } }
    private static bool Get(ReadOnlySpan<char> from, out long bits) { bits = 0; for(var i = from.Length - 1; i >= 0; i--) { var k = Abc.IndexOf(from[i]); if(k < 0) return false; bits = bits << 6 | (long)k; } return true; }

    /// <summary>The three smaller parts of a turn, 13 bits each, and which is left out.</summary>
    internal static void Say(StringBuilder to, Quaternion q) {
        q = Quaternion.Normalize(q); var big = 0; for(var i = 1; i < 4; i++) if(MathF.Abs(q[i]) > MathF.Abs(q[big])) big = i;
        if(q[big] < 0) q = -q;
        long bits = big; var at = 2;
        for(var i = 0; i < 4; i++) if(i != big) { bits |= (long)Math.Clamp((int)MathF.Round((q[i] / 1.41422f + .5f) * 8191), 0, 8191) << at; at += 13; }
        Put(to, bits, Turned);
    }
    internal static bool Read(ReadOnlySpan<char> from, out Quaternion q) {
        q = Quaternion.Identity; if(from.Length != Turned || !Get(from, out var bits)) return false;
        var big = (int)(bits & 3); bits >>= 2; var sum = 0f; var r = default(Quaternion);
        for(var i = 0; i < 4; i++) if(i != big) { r[i] = ((bits & 8191) / 8191f - .5f) * 1.41422f; bits >>= 13; sum += r[i] * r[i]; }
        r[big] = MathF.Sqrt(MathF.Max(0, 1 - sum)); q = Quaternion.Normalize(r);
        return true;
    }
    private static void Say(StringBuilder to, Vector3 v, float most) { long bits = 0; for(var i = 0; i < 3; i++) bits |= (long)Math.Clamp((int)MathF.Round((v[i] / most * .5f + .5f) * 16383), 0, 16383) << 14 * i; Put(to, bits, 7); }
    private static bool Read(ReadOnlySpan<char> from, float most, out Vector3 v) { v = default; if(!Get(from, out var bits)) return false; for(var i = 0; i < 3; i++) v[i] = ((bits >> 14 * i & 16383) / 16383f - .5f) * 2 * most; return true; }

    /// <param name="word">Which throw it is, 0 to 63: a new one's a new flight.</param>
    /// <param name="from">Everything's told from there: the place it's said to lie at.</param>
    internal static string Say(int word, int after, Vector3 at, Quaternion turn, Vector3 speed, Vector3 spin, Vector3 from) {
        var to = new StringBuilder(Thrown); Put(to, word & 63, 1); Put(to, Math.Clamp(after, 0, 4095), 2); Say(to, at - from, 32); Say(to, turn); Say(to, speed, 17); Say(to, spin, 62);
        return to.ToString();
    }
    internal static bool Read(ReadOnlySpan<char> s, Vector3 from, out int word, out int after, out Vector3 at, out Quaternion turn, out Vector3 speed, out Vector3 spin) {
        (word, after, at, turn, speed, spin) = (0, 0, default, Quaternion.Identity, default, default);
        if(s.Length != Thrown || !Get(s[..1], out var w) || !Get(s[1..3], out var a) || !Read(s[3..10], 32, out at) || !Read(s[10..17], out turn) || !Read(s[17..24], 17, out speed) || !Read(s[24..31], 62, out spin)) return false;
        (word, after, at) = ((int)w, (int)a, at + from);
        return true;
    }

    internal const int Broken = 31;
    /// <summary>...and that it's gone to pieces there: when, where it was hit, how.</summary>
    internal static string SayBroke(in TumbleRun.Smash s) {
        var to = new StringBuilder(Broken); Put(to, Math.Clamp(s.K, 0, 4095), 2); Say(to, s.At, 1); Say(to, s.Way, 1); Say(to, s.Speed, 17); Say(to, s.Spin, 62); Put(to, Math.Clamp((int)MathF.Round(s.Hard * 4), 0, 63), 1);
        return to.ToString();
    }
    internal static bool ReadBroke(ReadOnlySpan<char> s, out TumbleRun.Smash smash) {
        smash = default;
        if(s.Length != Broken || !Get(s[..2], out var k) || !Read(s[2..9], 1, out var at) || !Read(s[9..16], 1, out var way) || !Read(s[16..23], 17, out var speed) || !Read(s[23..30], 62, out var spin) || !Get(s[30..], out var hard) || way.LengthSquared() < .25f) return false;
        smash = new((int)k, at, Vector3.Normalize(way), speed, spin, hard / 4f);
        return true;
    }

    internal const int Hit = 10;
    /// <summary>...and that it's hit somebody: when, how fast it was going, how hard. Who: their ident after it.</summary>
    internal static string SayHit(in TumbleRun.Met m) { var to = new StringBuilder(Hit); Put(to, Math.Clamp(m.K, 0, 4095), 2); Say(to, m.Speed, 17); Put(to, Math.Clamp((int)MathF.Round(m.Hard * 3), 0, 63), 1); return to.ToString(); }
    internal static bool ReadHit(ReadOnlySpan<char> s, out TumbleRun.Met met) {
        met = default; if(s.Length != Hit || !Get(s[..2], out var k) || !Read(s[2..9], 17, out var speed) || !Get(s[9..], out var hard)) return false;
        met = new((int)k, speed, hard / 3f); return true;
    }

    /// <summary>How far under its middle something's lowest place is, lying like that.</summary>
    internal static float Under(Tumble.Shape s, Quaternion turn) {
        if(s.Ball > 0) return s.Ball;
        if(s.Pieces != null) return 0;
        if(!s.Round) { var y = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(turn)); return Vector3.Dot(Vector3.Abs(y), s.Half); }
        var up = Vector3.Transform(Vector3.UnitZ, turn).Y; var tilt = MathF.Sqrt(MathF.Max(0, 1 - up * up)); var low = 0f;
        foreach(var r in s.Rings) low = MathF.Min(low, up * r.X - tilt * r.Y);
        return -low;
    }
    /// <summary>How fast to throw something to get it there: the further, the longer it's in the air.</summary>
    internal static Vector3 Throw(Vector3 from, Vector3 to, float quick = 1) {
        var d = to - from; var flat = new Vector2(d.X, d.Z).Length(); var t = Math.Clamp((.22f + flat * .085f) / MathF.Max(quick, .2f), .22f, 1.3f);
        var v = d / t + Vector3.UnitY * (9.81f * t / 2); var fast = v.Length();
        return fast > 13 ? v * (13 / fast) : v;
    }
}
