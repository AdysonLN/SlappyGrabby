using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Holding something round by its size (Grip hand logic / Grip cup, GripTableData.cs): a bar (a toy's shaft, a body's
// shaft) or a cup (a toy's base, from its flat end). Its width - diameter / hand length (2.11 x wrist to middle knuckle) -
// looks up the hand's shape: every finger and thumb bone's way and its pad's facing in the hand's frame, mixed between the
// two nearest rows by log(width); and where the thing sits in that hand. Both hands, any size: the hand's own frame (x along
// the fingers, y out of the palm, z to its thumb's side) from its bones. Eased: the width, and the thumb (a bar: round it
// below 0.55, along it from 0.58) / the whole hand (a cup: hooked over the edge below 1.06, flat from 1.18) swapped over.
public sealed partial class Plugin {
    private sealed record GripRow(float Size, float[] Bones, float[] ThumbAlong, float[] Place);

    private sealed class GripState {
        public float LogWidth = float.NaN;
        public bool Far;           // (a bar: the thumb past round it; a cup: flat)
        public float FarMix;       // (0 to 1 toward that, eased)
    }
    private readonly Dictionary<(nint Actor, int Side), GripState> gripStates = new();
    private readonly Dictionary<(nint Skeleton, int Bone), (Vector3 Dir, Vector3 Pad)> gripBoneLocal = new();

    private static readonly string[] GripBones3 = { "j_hito_a", "j_hito_b", "iv_hito_c", "j_naka_a", "j_naka_b", "iv_naka_c", "j_kusu_a", "j_kusu_b", "iv_kusu_c",
                                                    "j_ko_a", "j_ko_b", "iv_ko_c", "j_oya_a", "j_oya_b" };
    private static readonly string[] GripBones2 = { "j_hito_a", "j_hito_b", "j_naka_a", "j_naka_b", "j_kusu_a", "j_kusu_b", "j_ko_a", "j_ko_b", "j_oya_a", "j_oya_b" };

    /// <summary>The hand's frame for the tables (model space): the wrist, x to the middle knuckle, y out of the palm, z to
    /// the thumb's side; the palm's length (wrist to middle knuckle). Rest: the skeleton's rest pose.</summary>
    private unsafe bool GripFrame(Body body, hkaPose* pose, int side, bool rest, out Vector3 wrist, out Vector3 x, out Vector3 y, out Vector3 z, out float palm) {
        wrist = x = y = z = default;
        palm = 0f;
        var s = SideName[side];
        int te = BoneIndex(body, pose, $"j_te_{s}"), naka = BoneIndex(body, pose, $"j_naka_a_{s}"), hito = BoneIndex(body, pose, $"j_hito_a_{s}"), ko = BoneIndex(body, pose, $"j_ko_a_{s}");
        if(te < 0 || naka < 0 || hito < 0 || ko < 0) return false;
        Vector3 At(int i) => RestTransform(pose, i).At;
        Vector3 knuckle, index, little;
        if(rest) { wrist = At(te); knuckle = At(naka); index = At(hito); little = At(ko); }
        else if(!Read(pose, te, out wrist, out _) || !Read(pose, naka, out knuckle, out _) || !Read(pose, hito, out index, out _) || !Read(pose, ko, out little, out _)) return false;
        palm = Vector3.Distance(wrist, knuckle);
        if(palm < 1e-4f) return false;
        x = (knuckle - wrist) / palm;
        var across = index - little;
        y = Vector3.Cross(across, x);
        if(y.LengthSquared() < 1e-12f) return false;
        y = Vector3.Normalize(y);
        // (which way is out of the palm: the solver's hand had y = across x x; the other hand is its mirror - which one
        // that is, checked against the palm's facing as posed, once)
        if(!rest && PalmNormal(body, pose, side, out var facing, out _, out _)) gripMirror[side] = Vector3.Dot(facing, y) < 0f ? -1 : 1;
        if(gripMirror[side] == 0) return false;
        if(gripMirror[side] < 0) y = -y;
        z = SafeNormal(across - x * Vector3.Dot(across, x) - y * Vector3.Dot(across, y), Vector3.Cross(x, y));
        return float.IsFinite(x.X + y.X + z.X);
    }

    private readonly int[] gripMirror = new int[2];   // (each hand: 1 as the solver's, -1 its mirror; 0 not known yet)

    /// <summary>A row's numbers mixed between the two nearest rows (by log width).</summary>
    private static void GripMix(GripRow[] rows, float logWidth, out GripRow a, out GripRow b, out float t) {
        var w = MathF.Exp(logWidth);
        if(w <= rows[0].Size) { a = b = rows[0]; t = 0; return; }
        if(w >= rows[^1].Size) { a = b = rows[^1]; t = 0; return; }
        var i = 0;
        while(i < rows.Length - 2 && rows[i + 1].Size < w) i++;
        a = rows[i];
        b = rows[i + 1];
        t = Math.Clamp((logWidth - MathF.Log(a.Size)) / (MathF.Log(b.Size) - MathF.Log(a.Size)), 0f, 1f);
    }

    /// <summary>The bone `k`'s way and pad (hand frame) at a width - limited to one side of a jump (lo..hi).</summary>
    private static (Vector3 Dir, Vector3 Pad) GripBoneAt(GripRow[] rows, float logWidth, int k, bool along, float lo = 0f, float hi = float.PositiveInfinity) {
        var lw = Math.Clamp(logWidth, lo > 0 ? MathF.Log(lo) : float.NegativeInfinity, float.IsPositiveInfinity(hi) ? float.PositiveInfinity : MathF.Log(hi));
        GripMix(rows, lw, out var a, out var b, out var t);
        float[] A = along ? a.ThumbAlong : a.Bones, B = along ? b.ThumbAlong : b.Bones;
        var o = k * 6;
        var dir = Vector3.Lerp(new Vector3(A[o], A[o + 1], A[o + 2]), new Vector3(B[o], B[o + 1], B[o + 2]), t);
        var pad = Vector3.Lerp(new Vector3(A[o + 3], A[o + 4], A[o + 5]), new Vector3(B[o + 3], B[o + 4], B[o + 5]), t);
        dir = SafeNormal(dir, Vector3.UnitX);
        pad = SafeNormal(pad - dir * Vector3.Dot(pad, dir), Vector3.UnitY);
        return (dir, pad);
    }

    /// <summary>Where the thing sits in the hand, mixed (palm lengths, degrees - GripRow.Place).</summary>
    private static float[] GripPlaceAt(bool cup, float width) {
        var rows = cup ? CupRows3 : BarRows3;
        GripMix(rows, MathF.Log(MathF.Max(width, 1e-3f)), out var a, out var b, out var t);
        var place = new float[5];
        for(var i = 0; i < 5; i++) place[i] = a.Place[i] + (b.Place[i] - a.Place[i]) * t;
        return place;
    }

    /// <summary>A thing's width for the tables: its diameter (model space) / this hand's length. False: no hand.</summary>
    private unsafe bool GripWidth(Body body, hkaPose* pose, int side, float diameter, out float width) {
        width = 0f;
        if(!GripFrame(body, pose, side, false, out _, out _, out _, out _, out var palm)) return false;
        width = Math.Clamp(diameter / (2.11f * palm), 0.02f, 6f);
        return true;
    }

    /// <summary>Where a thing of this diameter (model space) sits in the hand as posed now: a bar - its middle line's point
    /// in the grip and its way (toward the thumb's side); a cup - its flat end's middle and the way it stands out of the
    /// palm.</summary>
    private unsafe bool GripPlace(Body body, hkaPose* pose, int side, float diameter, bool cup, out Vector3 at, out Vector3 axis, out Vector3 fingers) {
        at = axis = fingers = default;
        if(!GripFrame(body, pose, side, false, out var wrist, out var x, out var y, out var z, out var palm)) return false;
        var p = GripPlaceAt(cup, Math.Clamp(diameter / (2.11f * palm), 0.02f, 6f));
        const float Rad = MathF.PI / 180f;
        fingers = x;
        if(cup) {
            at = wrist + x * (p[0] * palm) + y * (p[1] * palm) + z * (p[2] * palm);
            axis = SafeNormal(y + x * MathF.Sin(p[3] * Rad) + z * MathF.Sin(p[4] * Rad), y);
        } else {
            at = wrist + x * (p[0] * palm) + y * (p[1] * palm + diameter / 2);
            axis = SafeNormal(x * MathF.Sin(p[3] * Rad) + y * MathF.Sin(p[4] * Rad) + z * (MathF.Cos(p[3] * Rad) * MathF.Cos(p[4] * Rad)), z);
        }
        return true;
    }

    /// <summary>A bone's own way and pad (its local space): from the rest pose - its way to the next bone, its pad out of
    /// the palm (the thumb's: across the palm, as the solver's resting thumb).</summary>
    private unsafe (Vector3 Dir, Vector3 Pad)? GripLocal(Body body, hkaPose* pose, int side, string name, string? next, string? before) {
        var s = SideName[side];
        var index = BoneIndex(body, pose, $"{name}_{s}");
        if(index < 0) return null;
        var key = ((nint)pose->Skeleton, index);
        if(gripBoneLocal.TryGetValue(key, out var known)) return known;
        if(!GripFrame(body, pose, side, true, out _, out var x, out var y, out var z, out _)) return null;
        var rest = RestTransform(pose, index);
        var nextIndex = next != null ? BoneIndex(body, pose, $"{next}_{s}") : -1;
        var beforeIndex = before != null ? BoneIndex(body, pose, $"{before}_{s}") : -1;
        Vector3 dir;
        if(nextIndex >= 0) dir = RestTransform(pose, nextIndex).At - rest.At;
        else if(beforeIndex >= 0) dir = rest.At - RestTransform(pose, beforeIndex).At;   // (the last bone: on the way the one before points)
        else return null;
        dir = SafeNormal(dir, x);
        Vector3 pad;
        if(name.StartsWith("j_oya", StringComparison.Ordinal)) {
            var n0 = y * 0.25f - z;   // (the solver's resting thumb pad: (0, 0.25, -1) in the hand frame)
            pad = SafeNormal(n0 - dir * Vector3.Dot(n0, dir), y);
        } else pad = SafeNormal(y - dir * Vector3.Dot(y, dir), y);
        var back = Quaternion.Inverse(rest.Turn);
        var local = (Vector3.Transform(dir, back), Vector3.Transform(pad, back));
        if(gripBoneLocal.Count > 4096) gripBoneLocal.Clear();
        gripBoneLocal[key] = local;
        return local;
    }

    /// <summary>The fingers and thumb round a thing of this diameter (model space), from the tables: a bar (round it) or a
    /// cup (from its flat end). <paramref name="thumbAlong"/>: a bar's thumb along it, as on a sword. Eased.</summary>
    private unsafe bool TableGrip(nint actor, Body body, hkaPose* pose, int side, HashSet<int> touched, float diameter, bool cup, float dt, bool thumbAlong = false) {
        if(!GripFrame(body, pose, side, false, out _, out var x, out var y, out var z, out var palm)) return false;
        var s = SideName[side];
        var three = BoneIndex(body, pose, $"iv_naka_c_{s}") >= 0;
        var names = three ? GripBones3 : GripBones2;
        var rows = cup ? (three ? CupRows3 : CupRows2) : (three ? BarRows3 : BarRows2);
        var width = Math.Clamp(diameter / (2.11f * palm), 0.02f, 6f);
        if(!gripStates.TryGetValue((actor, side), out var st)) gripStates[(actor, side)] = st = new GripState();
        if(gripStates.Count > 64) { gripStates.Clear(); gripStates[(actor, side)] = st; }
        var want = MathF.Log(width);
        st.LogWidth = !float.IsFinite(st.LogWidth) || dt <= 0f ? want : st.LogWidth + (want - st.LogWidth) * Math.Clamp(dt * 8f, 0f, 1f);
        var w = MathF.Exp(st.LogWidth);
        // (the jump: a bar's thumb from round it to along it - a cup's whole hand from hooked to flat; picked with a margin,
        // then swapped over a moment)
        float jumpLo = cup ? 1.06f : 0.55f, jumpHi = cup ? 1.18f : 0.58f;
        if(w >= (cup ? 1.12f : 0.57f)) st.Far = true;
        else if(w <= jumpLo) st.Far = false;
        var mixWant = st.Far ? 1f : 0f;
        st.FarMix = dt <= 0f ? mixWant : st.FarMix + Math.Clamp(mixWant - st.FarMix, -dt / (cup ? 0.25f : 0.2f), dt / (cup ? 0.25f : 0.2f));
        Vector3 ToModel(Vector3 v) => x * v.X + y * v.Y + z * v.Z;
        for(var k = 0; k < names.Length; k++) {
            var name = names[k];
            var thumb = name.StartsWith("j_oya", StringComparison.Ordinal);
            var swapped = cup || thumb;   // (what the jump changes)
            (Vector3 Dir, Vector3 Pad) Side(bool far) {
                var useAlong = !cup && thumb && thumbAlong && !far;
                var thumbK = thumb ? (name == "j_oya_a" ? 0 : 1) : 0;
                return swapped ? GripBoneAt(rows, st.LogWidth, useAlong ? thumbK : k, useAlong, far ? jumpHi : 0f, far ? float.PositiveInfinity : jumpLo)
                               : GripBoneAt(rows, st.LogWidth, k, false);
            }
            var (dir, pad) = Side(false);
            if(swapped && st.FarMix > 0.001f) {
                var (dir2, pad2) = Side(true);
                dir = SafeNormal(Vector3.Lerp(dir, dir2, st.FarMix), dir2);
                pad = Vector3.Lerp(pad, pad2, st.FarMix);
                pad = SafeNormal(pad - dir * Vector3.Dot(pad, dir), pad2);
            }
            // (its own way and pad: to the next bone of the digit, or on from the one before)
            var stem = name[..name.LastIndexOf('_')];
            var letter = name[^1];
            var prefixB = stem.StartsWith("iv_", StringComparison.Ordinal) ? stem[3..] : stem[2..];
            string? next = letter switch {
                'a' => $"j_{prefixB}_b",
                'b' => thumb ? null : three ? $"iv_{prefixB}_c" : null,
                _ => null,
            };
            string? before = letter switch { 'b' => $"j_{prefixB}_a", 'c' => $"j_{prefixB}_b", _ => null };
            if(thumb && letter == 'b' && BoneIndex(body, pose, $"iv_oya_c_{s}") >= 0) next = "iv_oya_c";
            if(GripLocal(body, pose, side, name, next, before) is not { } local) continue;
            var index = BoneIndex(body, pose, $"{name}_{s}");
            if(!Read(pose, index, out var at, out var now)) continue;
            var wanted = TurnFrame(local.Dir, local.Pad, ToModel(dir), ToModel(pad));
            RotateSubtree(body, pose, index, at, Quaternion.Normalize(wanted * Quaternion.Inverse(now)), touched);
        }
        return true;
    }
}
