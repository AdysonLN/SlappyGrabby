using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

public struct RaceBone { public Vector3 At; public Quaternion Turn; public RaceBone(Vector3 at, Quaternion turn) => (At, Turn) = (at, turn); }

// How somebody sits in a kart: worked out once for every kind of body, for nine ways the wheel's turned and one more with both arms up, then only read. In their own room: y up, z ahead, x left,
// 0 where the kart touches the road; Scale: how big they are, that it fits.
public sealed class RaceSeat {
    public const int Turns = 9; public readonly RaceBone[][] Poses = new RaceBone[Turns + 1][]; public readonly bool[] Own; public readonly int[] Parents; public readonly int Head, Neck, Chest = -1; public readonly bool[] Arm; public readonly float Scale, Grows; public readonly bool Good;
    // (the kart, in metres: x ahead, y left, z up - race.py)
    private static readonly Vector3 Hip = new(-.017f, 0, .0330f), Wheel = new(.0225f, 0, .0485f), WheelAxis = Vector3.Normalize(new(-.72f, 0, .69f)); private const float Rim = .0150f, WheelTurns = 1.15f;
    private static Vector3 Kart(float x, float y, float z) => new(y, z, x); private static Vector3 Kart(Vector3 v) => new(v.Y, v.Z, v.X);

    /// <summary>names, parents, rest: the skeleton as it's made (its bones in its own room). head: how much bigger the head's to be.</summary>
    public RaceSeat(string[] names, int[] parents, RaceBone[] rest) {
        Parents = parents; var n = names.Length; Own = new bool[n]; Arm = new bool[n]; var ix = new Dictionary<string, int>(); for(var i = 0; i < n; i++) ix.TryAdd(names[i], i); int I(string s) => ix.TryGetValue(s, out var i) ? i : -1; Head = I("j_kao"); Neck = I("j_kubi"); Chest = I("j_sebo_c");
        foreach(var must in new[] { "j_kosi", "j_sebo_a", "j_sebo_c", "j_kubi", "j_kao", "j_asi_a_l", "j_asi_c_l", "j_asi_d_l", "j_asi_a_r", "j_asi_c_r", "j_asi_d_r", "j_ude_a_l", "j_ude_b_l", "j_te_l", "j_ude_a_r", "j_ude_b_r", "j_te_r" }) if(I(must) < 0) return;
        float Far(string a, string b) => Vector3.Distance(rest[I(a)].At, rest[I(b)].At); var legs = Far("j_asi_a_l", "j_asi_c_l") + Far("j_asi_c_l", "j_asi_d_l"); var body = Far("j_kosi", "j_kao"); if(!(legs > .02f && body > .02f)) return;
        // (as long in the back as the others; short legs just don't reach the pedals)
        Scale = Math.Clamp(.1f * MathF.Pow(.445f / body, .82f), .05f, .30f); Grows = body < .36f ? .66f : 1;
        for(var i = 0; i < n; i++) { var s2 = names[i]; Own[i] = s2 is "n_hara" or "j_kosi" or "j_kubi" or "j_kao" or "n_sippo_a" || Starts(s2, "j_sebo") || Starts(s2, "j_asi") || Starts(s2, "j_ude") || Starts(s2, "j_te_") || Starts(s2, "j_sako") || Starts(s2, "j_sk_") || Finger(s2) || Starts(s2, "n_h") && s2 != "n_hara_noanim_trans" || Starts(s2, "n_kata") || Starts(s2, "iv_asi") || Starts(s2, "iv_nitoukin"); Arm[i] = Own[i] && (Starts(s2, "j_ude") || Starts(s2, "j_te_") || Starts(s2, "j_sako") || Finger(s2) || Starts(s2, "n_hte") || Starts(s2, "n_hh") || Starts(s2, "n_hk")); }
        for(var t = 0; t <= Turns; t++) Poses[t] = Sits(names, rest, I, t == Turns ? 0 : t / (Turns - 1f) * 2 - 1, t == Turns); Good = true;
    }
    private static bool Starts(string s, string a) => s.StartsWith(a, StringComparison.Ordinal);
    private static bool Finger(string s) => (Starts(s, "j_") || Starts(s, "iv_")) && !Starts(s, "iv_asi") && (s.Contains("hito_") || s.Contains("naka_") || s.Contains("kusu_") || s.Contains("ko_a") || s.Contains("ko_b") || s.Contains("_ko_c") || s.Contains("oya_"));
    private static Quaternion About(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);
    private static Quaternion FromTo(Vector3 a, Vector3 b) { a = Vector3.Normalize(a); b = Vector3.Normalize(b); var d = Vector3.Dot(a, b); if(d < -.9999f) return Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI); var c = Vector3.Cross(a, b); return Quaternion.Normalize(new Quaternion(c, 1 + d)); }
    /// <summary>The turn that takes one pair of ways (the second square to the first) to another.</summary>
    private static Quaternion Frame(Vector3 a1, Vector3 a2, Vector3 b1, Vector3 b2) { var q = FromTo(a1, b1); var b = Vector3.Normalize(b1); var c = Vector3.Transform(a2, q); c = Vector3.Normalize(c - b * Vector3.Dot(c, b)); var d = Vector3.Normalize(b2 - b * Vector3.Dot(b2, b)); return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(b, MathF.Atan2(Vector3.Dot(Vector3.Cross(c, d), b), Vector3.Dot(c, d))) * q); }

    private RaceBone[] Sits(string[] names, RaceBone[] rest, Func<string, int> I, float steer, bool cheers) {
        var n = names.Length; var k = 1 / Scale; var D = new Quaternion[n]; var set = new bool[n]; var at = new Vector3[n]; void Set(string s, Quaternion q) { if(I(s) is >= 0 and var i) (D[i], set[i]) = (q, true); }
        Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ; var lean = steer * 7f; var back = cheers ? -2f : -11f;
        Quaternion Bent(float over, float side, float round) => Quaternion.Normalize(About(Y, round) * About(Z, -side) * About(X, over)); var hips = Bent(back, 0, 0);
        Set("n_hara", hips); Set("j_kosi", hips); Set("j_sebo_a", Bent(back + 1, lean * .4f, 0)); Set("j_sebo_b", Bent(back + 6, lean * .8f, steer * 2)); Set("j_sebo_c", Bent(cheers ? -8 : 2, lean, steer * 4)); Set("j_kubi", Bent(cheers ? -12 : 6, lean * .8f, steer * 9)); Set("j_kao", Bent(cheers ? -14 : 3, lean * .3f, steer * 20)); Set("n_sippo_a", Quaternion.Normalize(About(X, 62) * hips));
        // a first go through it, for where the hips and shoulders are; what's below them after that
        var hara = I("j_kosi"); var root = rest[hara].At; var where = Kart(Hip) * k; void Run() { for(var i = 0; i < n; i++) { var p = Parents[i]; if(!set[i]) D[i] = p >= 0 ? D[p] : Quaternion.Identity; at[i] = p >= 0 ? at[p] + Vector3.Transform(rest[i].At - rest[p].At, D[p]) : rest[i].At; if(names[i] is "j_kosi" or "n_hara") at[i] = where + (rest[i].At - root); if(names[i] == "j_sebo_a") at[i] = where + Vector3.Transform(rest[i].At - root, hips); } }
        for(var i = 0; i < n; i++) D[i] = Quaternion.Identity; Run(); (Vector3 Knee, bool Ok) Bend(Vector3 a, Vector3 to, float l1, float l2, Vector3 pole, out Vector3 end) { var d = to - a; var l = Math.Clamp(d.Length(), MathF.Abs(l1 - l2) + 1e-3f, (l1 + l2) * .995f); d = Vector3.Normalize(d); end = a + d * l; var x = (l1 * l1 - l2 * l2 + l * l) / (2 * l); var h = MathF.Sqrt(MathF.Max(0, l1 * l1 - x * x)); var up = Vector3.Normalize(pole - d * Vector3.Dot(pole, d)); return (a + d * x + up * h, true); }
        foreach(var side in new[] { 1, -1 }) {
            var s = side > 0 ? "_l" : "_r"; int a = I("j_asi_a" + s), c = I("j_asi_c" + s), d = I("j_asi_d" + s), e = I("j_asi_e" + s); float l1 = Vector3.Distance(rest[a].At, rest[c].At), l2 = Vector3.Distance(rest[c].At, rest[d].At); var foot = Kart(.0555f, side * .0145f, .0205f) * k;
            var (knee, _) = Bend(at[a], foot, l1, l2, Y + X * side * .38f, out var heel); var thigh = Frame(rest[c].At - rest[a].At, Z, knee - at[a], Y); var shin = Frame(rest[d].At - rest[c].At, Z, heel - knee, Y + Z * .3f); Set("j_asi_a" + s, thigh); Set("j_asi_b" + s, Quaternion.Slerp(thigh, shin, .5f)); Set("j_asi_c" + s, shin); Set("n_hizasoubi" + s, thigh); if(e >= 0) Set("j_asi_d" + s, Quaternion.Normalize(About(Y, side * 8) * About(X, -52)));
            // (a skirt: over the thighs, not down through the seat)
            Set("j_sk_f_a" + s, Quaternion.Slerp(hips, thigh, .93f)); Set("j_sk_s_a" + s, Quaternion.Slerp(hips, thigh, .74f)); Set("j_sk_b_a" + s, Quaternion.Slerp(hips, thigh, .52f));
        }
        Run();
        foreach(var side in new[] { 1, -1 }) {
            var s = side > 0 ? "_l" : "_r"; int a = I("j_ude_a" + s), b = I("j_ude_b" + s), h = I("j_te" + s); float l1 = Vector3.Distance(rest[a].At, rest[b].At), l2 = Vector3.Distance(rest[b].At, rest[h].At); Set("j_sako" + s, Quaternion.Normalize(About(Y, -side * (cheers ? 0 : 9)) * (I("j_sebo_c") is var sc && set[sc] ? D[sc] : Quaternion.Identity))); if(I("j_sako" + s) is >= 0 and var sako) { at[sako] = at[Parents[sako]] + Vector3.Transform(rest[sako].At - rest[Parents[sako]].At, D[Parents[sako]]); if(Parents[a] == sako) at[a] = at[sako] + Vector3.Transform(rest[a].At - rest[sako].At, D[sako]); }
            // where the hands are: at the wheel's sides, round with it
            var u = Vector3.UnitY; var v = Vector3.Cross(WheelAxis, u); var ang = steer * WheelTurns * .62f; var rim = u * MathF.Cos(ang) * side + v * MathF.Sin(ang) * side; var up = Vector3.Normalize(Vector3.Cross(WheelAxis, rim) * side); if(up.Z < 0) up = -up; Vector3 grip = Kart(Wheel + rim * Rim), thumb = Kart(up), into = Kart(Vector3.Normalize(-WheelAxis * .86f - rim * .30f)); var hand = Vector3.Distance(rest[h].At, rest[I("j_naka_a" + s) is >= 0 and var na ? na : h].At);
            Vector3 to, fingers; if(cheers) { to = at[a] + new Vector3(side * .22f, .92f, .10f) * (l1 + l2) * .93f; fingers = Vector3.Normalize(new Vector3(side * .12f, 1, .05f)); thumb = new Vector3(-side, .1f, .3f); } else { to = grip * k - into * hand * 1.05f - Kart(up) * hand * .10f; fingers = into; }
            var (elbow, _) = Bend(at[a], to, l1, l2, cheers ? new Vector3(side, 0, -.2f) : new Vector3(side * .75f, -.70f, -.10f), out var wrist); var upper = FromTo(Vector3.Transform(rest[b].At - rest[a].At, D[I("j_sebo_c")]), elbow - at[a]) * D[I("j_sebo_c")]; Set("j_ude_a" + s, Quaternion.Normalize(upper)); var fore = Quaternion.Normalize(FromTo(Vector3.Transform(rest[h].At - rest[b].At, upper), wrist - elbow) * upper);
            int mid = I("j_naka_a" + s), idx = I("j_hito_a" + s), pinky = I("j_ko_a" + s); if(mid < 0 || idx < 0 || pinky < 0) { Set("j_ude_b" + s, fore); Set("j_te" + s, fore); continue; }
            Vector3 f0 = Vector3.Normalize(rest[mid].At - rest[h].At), s0 = rest[idx].At - rest[pinky].At; var te = Frame(f0, s0, fingers, thumb); Set("j_te" + s, te);
            // (the forearm turns half of the way with the hand)
            var axis = Vector3.Normalize(wrist - elbow); var rel = te * Quaternion.Inverse(fore); var p = Vector3.Dot(new Vector3(rel.X, rel.Y, rel.Z), axis); var twist = Quaternion.Normalize(new Quaternion(axis * p, rel.W)); fore = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, twist.W < 0 ? -twist : twist, .5f) * fore); Set("j_ude_b" + s, fore);
            var palm = Vector3.Cross(fingers, Vector3.Normalize(thumb - fingers * Vector3.Dot(thumb, fingers))) * side; var curl = Vector3.Normalize(Vector3.Cross(fingers, palm)); foreach(var f in new[] { "hito", "naka", "kusu", "ko" }) { var bend = cheers ? 14f : 52f; Set($"j_{f}_a{s}", Quaternion.Normalize(About(curl, bend) * te)); Set($"j_{f}_b{s}", Quaternion.Normalize(About(curl, bend * 2.35f) * te)); Set($"iv_{f}_c{s}", Quaternion.Normalize(About(curl, bend * 3.2f) * te)); }
            Set("j_oya_a" + s, Quaternion.Normalize(About(curl, cheers ? 0 : 22) * te)); Set("j_oya_b" + s, Quaternion.Normalize(About(curl, cheers ? 0 : 48) * te)); foreach(var on in new[] { "n_hte" }) Set(on + s, Quaternion.Slerp(fore, te, .5f)); foreach(var on in new[] { "n_hhiji", "n_hijisoubi" }) Set(on + s, Quaternion.Slerp(upper, fore, .5f)); Set("n_hkata" + s, Quaternion.Slerp(D[I("j_sebo_c")], upper, .6f));
        }
        Run(); var o = new RaceBone[n]; for(var i = 0; i < n; i++) o[i] = new(at[i], Quaternion.Normalize(D[i] * rest[i].Turn)); return o;
    }

    /// <summary>Bone i as it is with the wheel turned that far (left is more than nothing), cheering that much.</summary>
    public RaceBone Of(int i, float steer, float cheers) {
        var f = (Math.Clamp(steer, -1, 1) + 1) / 2 * (Turns - 1); var a = Math.Min((int)f, Turns - 2); var t = f - a; ref var p = ref Poses[a][i]; ref var q = ref Poses[a + 1][i]; var r = new RaceBone(Vector3.Lerp(p.At, q.At, t), Mid(p.Turn, q.Turn, t)); if(cheers > .001f) { ref var c = ref Poses[Turns][i]; r = new(Vector3.Lerp(r.At, c.At, cheers), Mid(r.Turn, c.Turn, cheers)); } return r;
    }
    public static Quaternion Mid(Quaternion a, Quaternion b, float t) { if(Quaternion.Dot(a, b) < 0) b = -b; return Quaternion.Normalize(new Quaternion(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.W + (b.W - a.W) * t)); }
}
