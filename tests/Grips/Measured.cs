using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

/// <summary>Every kind of hold on many hands, big and small, with and without the fingers' last joints, round things of every size: what
/// RpGripWork gives against what it gave before APE worked it out (Was.cs). Fingertips and joints in millimetres of the hand.</summary>
internal static class Measured {
    private const int Hands = 24;
    private const float Tip = 1, Turn = .5f, Where = 1;     // (mm, degrees, mm: more than that shows)

    internal static void Run(Action<bool, string, object?> check, IReadOnlyList<(string Name, Func<object> How, float Spot)> holds, MethodInfo work, Func<Func<string, Vector3?>, object> formFrom) {
        var random = new Random(9);
        float In(float a, float b) => a + (float)random.NextDouble() * (b - a);
        Vector3 About(Vector3 v, float by) => v + new Vector3(In(-by, by), In(-by, by), In(-by, by));
        var hands = new List<(object Now, Was.RpHandForm Was, float Palm, float Size)>();
        string[] fingers = ["oya", "hito", "naka", "kusu", "ko"];
        for(var i = 0; i < Hands; i++) {
            var three = i % 3 != 2;
            Vector3[] root = [About(new(.30f, .12f, .28f), .03f), About(new(.98f, -.015f, .25f), .02f), new(1, 0, 0), About(new(.975f, -.008f, -.24f), .02f), About(new(.92f, .012f, -.495f), .03f)];
            float[] first = [In(.66f, .80f), In(.43f, .56f), In(.47f, .61f), In(.44f, .57f), In(.35f, .45f)];
            var thumb = Vector3.Normalize(About(new(.60f, .22f, .75f), .06f));
            var on = Vector3.Normalize(new Vector3(.99f, .10f, 0));
            var last = In(.50f, .60f);
            Vector3? Joint(string joint) {
                var f = Array.FindIndex(fingers, n => joint.Contains($"_{n}_"));
                var way = f == 0 ? thumb : on;
                return joint[^1] switch { 'a' => root[f], 'b' => root[f] + way * first[f], _ => three ? root[f] + way * (first[f] * (1 + last)) : null };
            }
            var now = formFrom(Joint);
            var was = new Was.RpHandForm { Three = three, ThumbWay = Vector3.Normalize(root[0] + thumb * first[0] - root[0]) };
            for(var f = 0; f < 5; f++) {
                was.Root[f] = root[f];
                was.Part[f, 0] = Vector3.Distance(root[f], root[f] + (f == 0 ? thumb : on) * first[f]);
                if(f == 0) { was.Part[0, 1] = was.Part[0, 0] * .30f; continue; }
                was.Part[f, 1] = three ? Vector3.Distance(root[f] + on * first[f], root[f] + on * (first[f] * (1 + last))) : was.Part[f, 0] * .50f;
                was.Part[f, 2] = was.Part[f, 0] * .30f;
            }
            // (a Lalafell's palm to a big Roegadyn's, and what's in it from two thirds to half as big again)
            hands.Add((now, was, In(.040f, .125f), In(.66f, 1.5f)));
        }
        var cases = holds.SelectMany(h => hands.Select((hand, i) => (h.Name, How: h.How(), h.Spot, Hand: hand, I: i))).ToArray();
        var off = new (float Tip, float Turn, float Where)[cases.Length];
        Parallel.For(0, cases.Length, k => {
            var c = cases[k];
            var now = work.Invoke(null, [c.How, c.Hand.Now, c.Hand.Palm, c.Hand.Size, c.Spot]);
            var was = Was.RpGripWork(HowWas(c.How), c.Hand.Was, c.Hand.Palm, c.Hand.Size, c.Spot);
            T Of<T>(string name) => (T)now!.GetType().GetProperty(name)!.GetValue(now)!;
            var mm = c.Hand.Palm * 1000;
            var where = Vector3.Distance(Of<Vector3>("At"), was.At) * mm;
            var turn = MathF.Max(Angle(Of<Vector3>("Axis"), was.Axis), Angle(Of<Vector3>("Side"), was.Side));
            var tip = 0f;
            foreach(var (a, b) in new[] { (Of<float[]?>("Shape"), was.Shape), (Of<float[]?>("After"), was.After) }) {
                if(a == null != (b == null)) { tip = float.PositiveInfinity; continue; }
                if(a == null) continue;
                for(var j = 0; j < 14; j++) for(var part = 0; part < 6; part += 3) turn = MathF.Max(turn, Angle(new(a.AsSpan(j * 6 + part, 3)), new(b!.AsSpan(j * 6 + part, 3))));
                for(var f = 0; f < 5; f++) tip = MathF.Max(tip, Vector3.Distance(End(a, c.Hand.Was, f), End(b!, c.Hand.Was, f)) * mm);
            }
            off[k] = (tip, turn, where);
        });
        foreach(var kind in Enumerable.Range(0, cases.Length).GroupBy(k => cases[k].Name.Split(',')[0])) {
            var worst = (Tip: kind.Max(k => off[k].Tip), Turn: kind.Max(k => off[k].Turn), Where: kind.Max(k => off[k].Where));
            var said = FormattableString.Invariant($"fingertip {worst.Tip:0.000} mm, joint {worst.Turn:0.000} degrees, spot {worst.Where:0.000} mm");
            var bad = kind.Where(k => !(off[k].Tip <= Tip && off[k].Turn <= Turn && off[k].Where <= Where)).Select(k => $"{cases[k].Name} on hand {cases[k].I} {off[k]}").ToList();
            check(bad.Count == 0, $"{kind.Key} on {Hands} hands, {kind.Count()} holds: {said}", $"{bad.Count}: {string.Join("; ", bad.Take(4))}");
        }
    }

    private static float Angle(Vector3 a, Vector3 b) {
        var (l, m) = (a.Length(), b.Length());
        return l < 1e-6f || m < 1e-6f ? l < 1e-6f == m < 1e-6f ? 0 : 180 : 2 * MathF.Asin(Math.Clamp(Vector3.Distance(a / l, b / m) / 2, 0, 1)) * 180 / MathF.PI;
    }

    // (z the other way, as the shapes have it)
    private static Vector3 End(float[] shape, Was.RpHandForm hand, int finger) {
        var at = hand.Root[finger];
        for(var part = 0; part < (finger == 0 ? 2 : 3); part++) {
            var j = finger == 0 ? part : 2 + (finger - 1) * 3 + part;
            at += new Vector3(shape[j * 6], shape[j * 6 + 1], -shape[j * 6 + 2]) * hand.Part[finger, part];
        }
        return at;
    }

    private static Was.RpHow HowWas(object how) {
        T Of<T>(string name) => (T)how.GetType().GetProperty(name)!.GetValue(how)!;
        return new(Enum.Parse<Was.RpHoldKind>(how.GetType().GetProperty("Kind")!.GetValue(how)!.ToString()!), Of<float>("Radius"), Of<bool>("Faces"), Of<bool>("Along"), Of<bool>("Second"), Of<bool>("Flat"), Of<int>("Pose"),
            Of<float?>("Turned"), Of<float>("OverX"), Of<float>("OverY"), Of<bool>("Barred"), Of<float>("Cone"), Of<bool>("Points"), Of<bool>("Upended"), Of<bool>("Front"), Of<bool>("Open"), Of<float>("Above"), Of<float>("Low"));
    }
}
