using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

/// <summary>A hand's joints and what the plugin did with them itself before APE's hand solvers: the sums as they were (HandPoserFingers.cs, FingerShape.cs),
/// on bones of its own. Only to compare with.</summary>
internal sealed class FingersWas {
    internal readonly record struct Bone(string Name, int On, Vector3 At, Quaternion Turn);
    private const float Rad = MathF.PI / 180;
    private static readonly string[] Fingers = ["hito", "naka", "kusu", "ko"];
    private readonly Bone[] rest;
    private readonly int side;
    private readonly string s;
    private readonly float mirror;
    internal readonly Vector3[] At;
    internal readonly Quaternion[] Turn;

    internal FingersWas(Bone[] rest, int side) {
        (this.rest, this.side) = (rest, side);
        (s, mirror) = side == 0 ? ("l", -1f) : ("r", 1f);
        At = rest.Select(b => b.At).ToArray();
        Turn = rest.Select(b => b.Turn).ToArray();
    }

    internal int Index(string name) => Array.FindIndex(rest, b => b.Name == $"{name}_{s}");
    internal void Rotate(int bone, Vector3 pivot, Quaternion turn) {
        for(var i = bone; i < rest.Length; i++) {
            var on = i;
            while(on > bone) on = rest[on].On;
            if(on != bone) continue;
            At[i] = pivot + Vector3.Transform(At[i] - pivot, turn);
            Turn[i] = Quaternion.Normalize(turn * Turn[i]);
        }
    }

    private static Vector3 Unit(Vector3 v, Vector3 or) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : or;
    private static Quaternion FromTo(Vector3 from, Vector3 to) {
        if(from.LengthSquared() < 1e-10f || to.LengthSquared() < 1e-10f) return Quaternion.Identity;
        (from, to) = (Vector3.Normalize(from), Vector3.Normalize(to));
        var dot = Vector3.Dot(from, to);
        if(dot > .99999f) return Quaternion.Identity;
        return Quaternion.Normalize(new(Vector3.Cross(from, to), 1 + dot));
    }
    private static Quaternion TurnFrame(Vector3 fromWay, Vector3 fromFace, Vector3 toWay, Vector3 toFace) {
        static Matrix4x4 Basis(Vector3 f, Vector3 n) {
            f = Vector3.Normalize(f);
            n = Vector3.Normalize(n - f * Vector3.Dot(n, f));
            var s = Vector3.Cross(f, n);
            return new(f.X, f.Y, f.Z, 0, n.X, n.Y, n.Z, 0, s.X, s.Y, s.Z, 0, 0, 0, 0, 1);
        }
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Matrix4x4.Transpose(Basis(fromWay, fromFace)) * Basis(toWay, toFace)));
    }

    /// <summary>Fingers, palm, and across to the little finger's side on the right hand, the index's on the left.</summary>
    internal (Vector3 F, Vector3 N, Vector3 Across, float Palm) Frame(bool atRest = false) {
        Vector3 Of(string name) => atRest ? rest[Index(name)].At : At[Index(name)];
        var line = Of("j_naka_a") - Of("j_te");
        var n = Vector3.Normalize(Vector3.Cross(line, Of("j_hito_a") - Of("j_ko_a"))) * -mirror;
        var f = Vector3.Normalize(line);
        return (f, n, Vector3.Cross(n, f), line.Length());
    }

    // ---- signs

    internal void PutFingers(float[] shape, string[] joints) {
        var (f, n, across, _) = Frame();
        Vector3 InHand(float x, float y, float z) => Unit(f * x + n * y + across * z * mirror, f);
        static string Finger(string joint) => joint[(joint.IndexOf('_') + 1)..joint.LastIndexOf('_')];
        var restAcross = rest[Index("j_hito_a")].At - rest[Index("j_ko_a")].At;
        for(var j = 0; j < joints.Length; j++) {
            var index = Index(joints[j]);
            if(index < 0) continue;
            var delta = Quaternion.Normalize(Turn[index] * Quaternion.Inverse(rest[index].Turn));
            var next = j + 1 < joints.Length && Finger(joints[j]) == Finger(joints[j + 1]) ? Index(joints[j + 1]) : -1;
            Vector3 dirNow, restDir;
            if(next >= 0) (dirNow, restDir) = (At[next] - At[index], rest[next].At - rest[index].At);
            else {
                var before = j > 0 && Finger(joints[j]) == Finger(joints[j - 1]) ? Index(joints[j - 1]) : -1;
                if(before < 0) continue;
                restDir = rest[index].At - rest[before].At;
                dirNow = Vector3.Transform(restDir, delta);
            }
            var sideNow = Vector3.Transform(restAcross - Vector3.Normalize(restDir) * Vector3.Dot(restAcross, Vector3.Normalize(restDir)), delta);
            var o = j * 6;
            // (the way exact, the roll as near as it goes)
            Rotate(index, At[index], TurnFrame(dirNow, sideNow, InHand(shape[o], shape[o + 1], shape[o + 2]), InHand(shape[o + 3], shape[o + 4], shape[o + 5])));
        }
    }

    // Where the pad that touches is, from the knuckle and the sign's own fingers (a right hand's: across is to the little finger's side).
    internal Vector3 ContactDigit(float[] shape, bool thumb, bool hook) {
        var (f, n, across, palm) = Frame();
        int j = thumb ? 0 : 2, a = Index(thumb ? "j_oya_a" : "j_hito_a"), b = Index(thumb ? "j_oya_b" : "j_hito_b"), c = Index("iv_hito_c");
        var from = (At[a] - At[Index("j_te")]) / palm;
        Vector3 Ray(int joint) => new(shape[6 * joint], shape[6 * joint + 1], shape[6 * joint + 2]);
        var tip = new Vector3(Vector3.Dot(from, f), Vector3.Dot(from, n), Vector3.Dot(from, across) * mirror) + Vector3.Distance(At[a], At[b]) / palm * Ray(j) + (thumb ? .39f : .52f) * Ray(j + 1);
        if(hook && c >= 0) tip += (.52f - Math.Clamp(Vector3.Distance(At[b], At[c]) / palm, 0, .52f)) * (Ray(j + 2) - Ray(j + 1));
        return tip;
    }

    internal static Vector3 WristFor(int side, Vector3 fingers, Vector3 palm, float hand, Vector3 tip, Vector3 target) =>
        target - hand * (tip.X * fingers + tip.Y * palm + tip.Z * (side == 0 ? -1 : 1) * Vector3.Cross(palm, fingers));

    /// <summary>The upper arm's bone alone, then the forearm with the hand.</summary>
    internal void Twist(float upper, float fore) {
        int a = Index("j_ude_a"), b = Index("j_ude_b"), c = Index("j_te");
        Quaternion Round(int from, int to, float degrees) => Quaternion.CreateFromAxisAngle(Vector3.Normalize(At[to] - At[from]), Math.Clamp(degrees, -180, 180) * -mirror * Rad);
        Turn[a] = Quaternion.Normalize(Round(a, b, upper) * Turn[a]);
        if(fore != 0) Rotate(b, At[b], Round(b, c, fore));
    }

    // ---- closed onto a toy

    /// <summary>Each finger curled till it just touches a round bar from <paramref name="from"/> along it on, tried on the pose itself.</summary>
    internal void ToyWrap(Vector3 lineAt, Vector3 lineWay, float radius, float from, float dt, float[] curls) {
        var (f, n, _, _) = Frame();
        var hinge = Unit(Vector3.Cross(f, n), Vector3.UnitX);
        int a0 = Index("j_naka_a"), b0 = Index("j_naka_b");
        if(a0 >= 0 && b0 >= 0) {
            var before = At[b0];
            Rotate(a0, At[a0], Quaternion.CreateFromAxisAngle(hinge, .3f));
            var wrong = Vector3.Dot(At[b0] - before, n) < 0;
            Rotate(a0, At[a0], Quaternion.CreateFromAxisAngle(hinge, -.3f));
            if(wrong) hinge = -hinge;
        }
        for(var d = 0; d < Fingers.Length; d++) {
            int a = Index($"j_{Fingers[d]}_a"), b = Index($"j_{Fingers[d]}_b"), c = Index($"iv_{Fingers[d]}_c");
            if(a < 0 || b < 0) continue;
            void Curl(float angle) {
                Rotate(a, At[a], Quaternion.CreateFromAxisAngle(hinge, angle * .45f));
                Rotate(b, At[b], Quaternion.CreateFromAxisAngle(hinge, angle * .55f));
            }
            float Clear(float angle) {
                Curl(angle);
                Vector3 pa = At[a], pb = At[b], pc = c >= 0 ? At[c] : pb + (pb - pa) * .6f, tip = pc + (pc - pb) * .8f;
                Rotate(b, At[b], Quaternion.CreateFromAxisAngle(hinge, -angle * .55f));
                Rotate(a, At[a], Quaternion.CreateFromAxisAngle(hinge, -angle * .45f));
                var least = 1f;
                foreach(var p in new[] { Vector3.Lerp(pa, pb, .5f), pb, Vector3.Lerp(pb, pc, .5f), pc, Vector3.Lerp(pc, tip, .5f), tip }) {
                    var along = Vector3.Dot(p - lineAt, lineWay);
                    if(along >= from) least = MathF.Min(least, (p - lineAt - lineWay * along).Length() - radius - .0075f);
                }
                return least;
            }
            float lo = -.6f, hi = .6f, want;
            if(Clear(lo) < 0) want = lo;
            else if(Clear(hi) >= 0) want = hi;
            else {
                for(var step = 0; step < 7; step++) { var mid = .5f * (lo + hi); if(Clear(mid) >= 0) lo = mid; else hi = mid; }
                want = lo;
            }
            curls[d] = dt <= 0 || !float.IsFinite(curls[d]) ? want : curls[d] + (want - curls[d]) * Math.Clamp(dt * 16, 0, 1);
            Curl(curls[d]);
        }
    }

    // ---- round something by its size

    internal sealed record Row(float Size, float[] Bones, float[] ThumbAlong, float[] Place);
    private float logWidth = float.NaN, farMix;
    private bool far;

    internal static (Row A, Row B, float T) Mix(Row[] rows, float logWidth) {
        var w = MathF.Exp(logWidth);
        if(w <= rows[0].Size) return (rows[0], rows[0], 0);
        if(w >= rows[^1].Size) return (rows[^1], rows[^1], 0);
        var i = 0;
        while(i < rows.Length - 2 && rows[i + 1].Size < w) i++;
        return (rows[i], rows[i + 1], Math.Clamp((logWidth - MathF.Log(rows[i].Size)) / (MathF.Log(rows[i + 1].Size) - MathF.Log(rows[i].Size)), 0, 1));
    }

    private static (Vector3 Dir, Vector3 Pad) GripBoneAt(Row[] rows, float logWidth, int k, bool along, float lo = 0, float hi = float.PositiveInfinity) {
        var (a, b, t) = Mix(rows, Math.Clamp(logWidth, lo > 0 ? MathF.Log(lo) : float.NegativeInfinity, float.IsPositiveInfinity(hi) ? float.PositiveInfinity : MathF.Log(hi)));
        float[] A = along ? a.ThumbAlong : a.Bones, B = along ? b.ThumbAlong : b.Bones;
        var o = k * 6;
        var dir = Unit(Vector3.Lerp(new(A[o], A[o + 1], A[o + 2]), new(B[o], B[o + 1], B[o + 2]), t), Vector3.UnitX);
        var pad = Vector3.Lerp(new(A[o + 3], A[o + 4], A[o + 5]), new(B[o + 3], B[o + 4], B[o + 5]), t);
        return (dir, Unit(pad - dir * Vector3.Dot(pad, dir), Vector3.UnitY));
    }

    internal void TableGrip(Row[] rows, string[] names, float diameter, bool cup, float dt, bool thumbAlong) {
        var three = Index("iv_naka_c") >= 0;
        var (x, y, _, palm) = Frame();
        var z = Vector3.Cross(x, y) * mirror;
        var (rx, ry, _, _) = Frame(atRest: true);
        var rz = Vector3.Cross(rx, ry) * mirror;
        var want = MathF.Log(Math.Clamp(diameter / (2.11f * palm), .02f, 6));
        logWidth = !float.IsFinite(logWidth) || dt <= 0 ? want : logWidth + (want - logWidth) * Math.Clamp(dt * 8, 0, 1);
        var w = MathF.Exp(logWidth);
        float jumpLo = cup ? 1.06f : .55f, jumpHi = cup ? 1.18f : .58f;
        if(w >= (cup ? 1.12f : .57f)) far = true;
        else if(w <= jumpLo) far = false;
        var step = dt / (cup ? .25f : .2f);
        farMix = dt <= 0 ? far ? 1 : 0 : farMix + Math.Clamp((far ? 1 : 0) - farMix, -step, step);
        Vector3 ToModel(Vector3 v) => x * v.X + y * v.Y + z * v.Z;
        for(var k = 0; k < names.Length; k++) {
            var name = names[k];
            var thumb = name.StartsWith("j_oya");
            var swapped = cup || thumb;
            (Vector3 Dir, Vector3 Pad) Side(bool over) {
                var along = !cup && thumb && thumbAlong && !over;
                return swapped ? GripBoneAt(rows, logWidth, along ? name == "j_oya_a" ? 0 : 1 : k, along, over ? jumpHi : 0, over ? float.PositiveInfinity : jumpLo) : GripBoneAt(rows, logWidth, k, false);
            }
            var (dir, pad) = Side(false);
            if(swapped && farMix > .001f) {
                var (dir2, pad2) = Side(true);
                dir = Unit(Vector3.Lerp(dir, dir2, farMix), dir2);
                pad = Vector3.Lerp(pad, pad2, farMix);
                pad = Unit(pad - dir * Vector3.Dot(pad, dir), pad2);
            }
            var digit = name.Split('_')[1];
            int index = Index(name), next = name[^1] switch { 'a' => Index($"j_{digit}_b"), 'b' when three || thumb => Index($"iv_{digit}_c"), _ => -1 };
            var before = name[^1] switch { 'b' => Index($"j_{digit}_a"), 'c' => Index($"j_{digit}_b"), _ => -1 };
            if(index < 0 || next < 0 && before < 0) continue;
            var own = Unit(next >= 0 ? rest[next].At - rest[index].At : rest[index].At - rest[before].At, rx);
            var facing = thumb ? ry * .25f - rz : ry;
            var wanted = TurnFrame(own, facing - own * Vector3.Dot(facing, own), ToModel(dir), ToModel(pad)) * rest[index].Turn;
            Rotate(index, At[index], Quaternion.Normalize(wanted * Quaternion.Inverse(Turn[index])));
        }
    }

    // ---- as in an example

    private static readonly Vector3 ThumbOpen = Vector3.Normalize(new(.5f, -.1f, -.86f));
    internal void PoseFingers((string Joint, string Next, Vector3 Way)[] joints, float open, float thumbOpens) {
        var (f, n, across, _) = Frame();
        Vector3 InHand(Vector3 way) => Vector3.Normalize(f * way.X + n * way.Y + across * way.Z * mirror);
        var keep = 1 - open * .55f;
        var before = f;
        var turnSoFar = Quaternion.Identity;
        string? finger = null;
        foreach(var (joint, next, way) in joints) {
            var name = joint[..joint.LastIndexOf('_')];
            if(name != finger) { finger = name; before = f; turnSoFar = Quaternion.Identity; }
            int index = Index(joint), onward = Index(next);
            if(index < 0 || onward < 0) continue;
            var wanted = InHand(way);
            if(open > 0) {
                if(name == "j_oya") wanted = Vector3.Transform(wanted, Quaternion.Slerp(Quaternion.Identity, FromTo(wanted, InHand(ThumbOpen)), Math.Clamp(open * thumbOpens, 0, 1)));
                else {
                    var carried = Vector3.Transform(wanted, turnSoFar);
                    var opened = Vector3.Transform(before, Quaternion.Slerp(Quaternion.Identity, FromTo(before, carried), keep));
                    turnSoFar = Quaternion.Normalize(FromTo(carried, opened) * turnSoFar);
                    wanted = opened;
                }
            }
            before = wanted;
            Rotate(index, At[index], FromTo(At[onward] - At[index], wanted));
        }
    }

    internal void StrapCurl(float curl, float thumb) {
        var (f, n, _, _) = Frame();
        foreach(var (joint, next, share) in new[] { ("j_oya_a", "j_oya_b", .45f), ("j_oya_b", "iv_oya_c", .55f) }) {
            int i = Index(joint), on = Index(next);
            if(i >= 0) Rotate(i, At[i], Quaternion.CreateFromAxisAngle(Unit(Vector3.Cross(on >= 0 ? Unit(At[on] - At[i], f) : f, n), Vector3.UnitX), thumb * share * MathF.PI / 180));
        }
        foreach(var finger in new[] { "hito", "naka", "kusu", "ko" }) foreach(var (part, share) in new[] { ("a", .4f), ("b", .6f) }) {
            var i = Index($"j_{finger}_{part}");
            Rotate(i, At[i], Quaternion.CreateFromAxisAngle(Unit(Vector3.Cross(f, n), Vector3.UnitX), curl * share * MathF.PI / 180));
        }
    }

    internal void ExactHand(IEnumerable<(string Joint, Quaternion K)> joints) {
        var hand = Index("j_te");
        var carry = Turn[hand] * Quaternion.Inverse(rest[hand].Turn);
        foreach(var (joint, k) in joints) {
            var bone = Index(joint);
            if(bone >= 0) Rotate(bone, At[bone], Quaternion.Normalize(Quaternion.Normalize(carry * k * rest[bone].Turn) * Quaternion.Inverse(Turn[bone])));
        }
    }

    internal void FingeringHand((string Joint, Quaternion Local)[] locals, Vector3 middleAt, Vector3 lastAt, Vector3 tipAt, Vector3 indexBeside, float knuckleBend, float middleBend, float lastBend) {
        foreach(var (joint, local) in locals) {
            var bone = Index(joint);
            if(bone >= 0) Rotate(bone, At[bone], Quaternion.Normalize(Quaternion.Normalize(Turn[rest[bone].On] * local) * Quaternion.Inverse(Turn[bone])));
        }
        var (f, n, across, _) = Frame();
        var hinge = Unit(Vector3.Cross(f, n), across);
        foreach(var (finger, lean, beside) in new[] { ("hito", .04f, indexBeside), ("naka", 0f, Vector3.Zero) }) {
            int knuckle = Index($"j_{finger}_a"), middle = Index($"j_{finger}_b"), last = Index($"iv_{finger}_c");
            if(last >= 0) {
                Rotate(knuckle, At[knuckle], FromTo(At[middle] - At[knuckle], middleAt + beside - At[knuckle]));
                Rotate(middle, At[middle], FromTo(At[last] - At[middle], lastAt + beside - At[middle]));
                var onward = Vector3.Transform(Vector3.Transform(At[last] - At[middle], Quaternion.Inverse(Turn[middle])), Turn[last]);
                Rotate(last, At[last], FromTo(onward, tipAt + beside - At[last]));
                continue;
            }
            var first = f * MathF.Cos(knuckleBend) + n * MathF.Sin(knuckleBend);
            Rotate(knuckle, At[knuckle], FromTo(At[middle] - At[knuckle], Unit(first + across * lean * mirror, first)));
            Rotate(middle, At[middle], Quaternion.CreateFromAxisAngle(hinge, middleBend + lastBend));
        }
    }

    // ---- onto what it holds

    internal readonly record struct Wrap(Vector3 At, Vector3 Dir, bool Straight, float Thickness, float Spread, float Lift, float Twist, float Hinge, float BaseBend, float? Laid);
    internal readonly float[] Curl = new float[5], Goal = [float.NaN, float.NaN, float.NaN, float.NaN, float.NaN];

    /// <param name="skin">A digit's skin and whether each point hangs on its second joint. Empty: its joints instead.</param>
    internal void WrapFingers(in Wrap how, Func<Vector3, float> gap, Func<FingersWas, int, List<(Vector3 At, bool OnTip)>> skin, bool turnToLook, float dt) {
        var (f, n, _, _) = Frame();
        var hinge = Unit(Vector3.Cross(f, n), Vector3.UnitX);
        for(var i = 0; i <= Fingers.Length; i++) {
            var thumb = i == Fingers.Length;
            var digit = thumb ? "oya" : Fingers[i];
            int a = Index($"j_{digit}_a"), b = Index($"j_{digit}_b"), c = Index($"iv_{digit}_c");
            if(a < 0 || b < 0) continue;
            Vector3 digitHinge = hinge, tipHinge = hinge;
            if(thumb) {
                var dir = Unit(At[b] - At[a], f);
                Rotate(a, At[a], Quaternion.Normalize(Quaternion.CreateFromAxisAngle(n, how.Spread * Rad * mirror) * Quaternion.CreateFromAxisAngle(Unit(Vector3.Cross(dir, n), hinge), how.Lift * Rad) *
                    Quaternion.CreateFromAxisAngle(dir, how.Twist * Rad * mirror)));
                if(how.Laid is { } spread) {
                    var line = Unit(At[b] - At[a], f);
                    var level = line - n * Vector3.Dot(line, n);
                    Rotate(a, At[a], FromTo(line, Unit(f * MathF.Cos(spread * Rad) + Unit(level - f * Vector3.Dot(level, f), hinge) * MathF.Sin(spread * Rad), line)));
                }
                dir = Unit(At[b] - At[a], f);
                digitHinge = Vector3.Transform(Unit(Vector3.Cross(dir, n), hinge), Quaternion.CreateFromAxisAngle(dir, how.Hinge * Rad * mirror));
                var toward = Unit(n - dir * Vector3.Dot(n, dir), Unit(Vector3.Cross(dir, n), hinge));
                tipHinge = Unit(-(toward * .79f + Vector3.Cross(dir, toward) * .61f * (side == 0 ? 1 : -1)), digitHinge);
                var tipDir = c < 0 ? dir : Unit(At[c] - At[b], dir);
                if(Vector3.Dot(Vector3.Transform(tipDir, Quaternion.CreateFromAxisAngle(tipHinge, .3f)) - tipDir, n) < 0) tipHinge = -tipHinge;
                if(how.Laid != null) tipHinge = Vector3.Transform(-Vector3.UnitZ, Turn[a]);
            }
            float bendA = !thumb ? 45 : how.Laid != null ? MathF.Max(how.BaseBend, 40) : how.BaseBend, bendB = !thumb ? 55 : how.Laid != null ? 30 : 0;
            if(thumb && how.Straight) {
                var off = At[b] + (At[b] - At[a]) * .9f - how.At;
                var onto = Vector3.Cross(Unit(At[b] - At[a], f), -(off - how.Dir * Vector3.Dot(off, how.Dir)));
                if(onto.LengthSquared() > 1e-10f) digitHinge = Vector3.Normalize(onto);
                bendA = 45;
            }
            if(float.IsNaN(Goal[i]) || turnToLook) {
                var points = skin(this, i);
                var thickness = .002f;
                if(points.Count == 0) {
                    thickness = how.Thickness;
                    var end = !thumb && c >= 0 ? At[c] : At[b] + (At[b] - At[a]) * .8f;
                    points = [(At[b], true), (end, true), (end + Unit(end - At[b], f) * Vector3.Distance(At[b], end) * .9f, true)];
                }
                Goal[i] = Search(points, At[a], At[b], digitHinge, tipHinge, bendA, bendB, p => gap(p) - thickness);
            }
            Curl[i] += (Goal[i] - Curl[i]) * (1 - MathF.Exp(-dt * (Goal[i] < Curl[i] ? 22 : 10)));
            if(MathF.Abs(Curl[i]) < 1e-4f) continue;
            var turn = Quaternion.CreateFromAxisAngle(digitHinge, Curl[i] * bendA * Rad);
            Rotate(a, At[a], turn);
            Rotate(b, At[b], Quaternion.CreateFromAxisAngle(Unit(Vector3.Transform(tipHinge, turn), tipHinge), TipCurl(Curl[i]) * bendB * Rad));
        }
    }

    private static float TipCurl(float t) => t >= 0 ? t : t * .25f;

    private static float Search(List<(Vector3 At, bool OnTip)> points, Vector3 pivotA, Vector3 pivotB, Vector3 digitHinge, Vector3 tipHinge, float bendA, float bendB, Func<Vector3, float> gap) {
        const float Least = -.35f, Most = 1;
        const int Samples = 12;
        var length = points.Max(p => Vector3.Distance(p.At, pivotA));
        for(var k = points.Count - 1; k >= 0 && points.Count > 2; k--) if(Vector3.Distance(points[k].At, pivotA) < length * .35f) points.RemoveAt(k);
        float Closest(float t) {
            var ra = Quaternion.CreateFromAxisAngle(digitHinge, t * bendA * Rad);
            var rb = Quaternion.CreateFromAxisAngle(Unit(Vector3.Transform(tipHinge, ra), tipHinge), TipCurl(t) * bendB * Rad);
            var pivotBNow = pivotA + Vector3.Transform(pivotB - pivotA, ra);
            var closest = float.MaxValue;
            foreach(var (at, onTip) in points) {
                var q = pivotA + Vector3.Transform(at - pivotA, ra);
                if(onTip) q = pivotBNow + Vector3.Transform(q - pivotBNow, rb);
                closest = MathF.Min(closest, gap(q));
            }
            return closest;
        }
        float At(int k) => Least + (Most - Least) * k / Samples;
        float Refine(float clear, float blocked) {
            for(var r = 0; r < 6; r++) {
                var mid = (clear + blocked) / 2;
                if(Closest(mid) >= 0) clear = mid; else blocked = mid;
            }
            return clear;
        }
        var startAt = Math.Clamp((int)MathF.Round(Samples * (0 - Least) / (Most - Least)), 0, Samples);
        var previous = At(startAt);
        var (target, best) = (previous, Closest(previous));
        if(best >= 0) for(var k = startAt + 1; k <= Samples; k++) {
            var gapAt = Closest(At(k));
            if(!(gapAt >= 0)) return Refine(previous, At(k));
            if(gapAt < best) (target, best) = (At(k), gapAt);
            previous = At(k);
        }
        else for(var k = startAt - 1; k >= 0; k--) {
            var gapAt = Closest(At(k));
            if(gapAt >= 0) return Refine(At(k), previous);
            if(gapAt > best + .001f) (target, best) = (At(k), gapAt);
            previous = At(k);
        }
        return target;
    }
}
