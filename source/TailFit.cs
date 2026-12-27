using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Ape;
using Ape.Posing;

namespace GrabbySlappy;

// A held tail: the hand closes round its skin, not round its bones' line with a set thickness. A tail's mesh isn't a tube
// round its bones - fat at the base, thin at the tip, its middle a few centimetres off the line (up, to one side) - so
// the fist floated off the fur. Its skin's middle and thickness along it are worked out once per skin (rest pose), a few
// spots per bone, each kept in its bone's own space; held, they're moved with the bones as posed - a few spots, not the
// whole skin. The hand aims at that middle (HandPoserAim.cs) and the tail's bent to bring that middle to the hand (UpdateReach):
// both by the same spot. No tail skin read, or none near that spot: the bones' line and the thickness setting, as before.
//   - The wheel's thickness setting (TailRadius) is then a change to what's measured: its usual 2.5 cm is none, more is
//     thicker by that much, less thinner.
//   - The whole body measured (MeasuredBodies.cs): the same made from its tail's rings, not from the skin's points.
/// <summary>A tail's skin along its bones (rest pose): every few centimetres, its middle off the bones' line and how far
/// out its skin is - each in the bone that spot moves with's own space.</summary>
internal sealed class TailFit {
    public string[] Chain = Array.Empty<string>();    // (the chain it's for: its bones' names)
    public bool For(string[] names, int count) => Chain.AsSpan().SequenceEqual(names.AsSpan(0, count));
    public bool Ok;                                  // (made: else no tail skin, or no bones to put it on)
    public int[] Link = Array.Empty<int>();           // each spot (evenly along it, base to tip): the link it moves with
    public Vector3[] Local = Array.Empty<Vector3>();  // ...the skin's middle there, off the line (that bone's own space)
    public float[] Radius = Array.Empty<float>();     // ...where the fingers close round it (that bone's size); NaN: no skin near
}

/// <summary>Computes and caches cross-sectional centerlines and skin radii along tails and ears so gripping hands wrap the fur.</summary>
internal static class TailFits {
    private const int TailFitPerLink = 4;          // (spots per bone)
    private const float TailFitSink = 0.9f;        // (the fingers close a bit inside the skin's middle distance: into the fur)
    internal const float TailRadiusUsual = 0.025f;  // (the thickness setting's own: measured, that's no change)

    /// <summary>Someone's tail along a chain: as measured on their body, else on their skin's points. An ear: as measured only.
    /// Null: neither.</summary>
    private static TailFit? TailFitFor(nint actor, string[] names, int count) {
        if(count < 2 || count > names.Length) return null;
        var part = !names[0].Contains("_sippo_", StringComparison.Ordinal) ? names[0].EndsWith("_l", StringComparison.Ordinal) ? 1 : 2 : 0;
        if(MeasuredFor(actor) is { } m && (part == 0 ? m.Parts!.Tail : m.Parts!.Ear(part == 1)) is { } tube) {
            var fit = m.Outfit!.Fits[part];
            if(fit == null || !fit.For(names, count)) m.Outfit.Fits[part] = fit = MakeTailFit(m.Body!, tube, names, count);
            if(fit.Ok) return fit;
        }
        return part == 0 && Skin(actor) is { } cloud ? TailFitOf(cloud, names, count) : null;
    }

    /// <summary>A skin's tail along a chain (made once, kept with the skin). Null: no tail read in it.</summary>
    internal static TailFit? TailFitOf(SkinCloud cloud, string[] names, int count) {
        if(!cloud.HasTail || count < 2 || count > names.Length) return null;
        if(cloud.TailFit is { } known && known.For(names, count)) return known.Ok ? known : null;
        var fit = MakeTailFit(cloud, names, count);
        cloud.TailFit = fit;
        return fit.Ok ? fit : null;
    }

    internal static TailFit MakeTailFit(SkinCloud cloud, string[] names, int count) {
        var fit = new TailFit { Chain = names[..count] };
        var turn = new Quaternion[count];
        var size = new float[count];
        var joint = new Vector3[count + 1];
        for(var i = 0; i < count; i++) {
            if(!cloud.Rest.TryGetValue(names[i], out var rest)) return fit;
            joint[i] = rest.At;
            turn[i] = rest.Turn;
            size[i] = MathF.Max(rest.Scale.Y, 1e-4f);
        }
        var start = TailLine(joint);
        var total = start[count];
        if(total < 1e-3f) return fit;
        // each tail skin point: how far along the line it sits (its nearest spot on it)
        var points = new List<(float S, Vector3 At)>();
        foreach(var v in cloud.Vertices)
            if(v.Kind == ZoneKind.Tail && AlongTail(joint, start, v.Rest, out var s)) points.Add((s, v.Rest));
        if(points.Count < 8) return fit;
        points.Sort((a, b) => a.S.CompareTo(b.S));
        var spots = count * TailFitPerLink + 1;
        fit.Link = new int[spots];
        fit.Local = new Vector3[spots];
        fit.Radius = new float[spots];
        for(var k = 0; k < spots; k++) {
            var s = total * k / (spots - 1);
            var link = 0;
            while(link < count - 1 && s > start[link + 1]) link++;
            fit.Link[k] = link;
            fit.Radius[k] = float.NaN;
            // the skin points nearest along it on either side; a tail's are in rings, centimetres apart: each side's ring
            // counts by how near it is (a window as wide as the gap between them - the one between two rings in between)
            var after = points.BinarySearch((s, Vector3.Zero), Comparer<(float S, Vector3 At)>.Create((a, b) => a.S.CompareTo(b.S)));
            if(after < 0) after = ~after;
            var toAfter = after < points.Count ? points[after].S - s : float.PositiveInfinity;
            var toBefore = after > 0 ? s - points[after - 1].S : float.PositiveInfinity;
            float window;
            if(float.IsFinite(toAfter) && float.IsFinite(toBefore)) {
                if(toAfter + toBefore > 0.12f) continue;   // (no skin near: a gap in it)
                window = toAfter + toBefore;
            } else {
                var near = MathF.Min(toAfter, toBefore);
                if(near > 0.03f) continue;   // (past its ends)
                window = 2 * near;
            }
            window = Math.Clamp(window, 0.02f, 0.12f);
            var dir = Vector3.Normalize(joint[link + 1] - joint[link]);
            var onLine = PinSolver.PathPoint(joint, 0, s);
            // Linear weights, even where only a few points of the fur were read.
            float weight = 0;
            var middle = Vector3.Zero;
            foreach(var (pointS, at) in points) {
                var w = 1 - MathF.Abs(pointS - s) / window;
                if(w <= 0) continue;
                weight += w;
                middle += at * w;
            }
            if(weight < 1e-3f) continue;
            middle /= weight;
            var off = middle - onLine;
            off -= dir * Vector3.Dot(off, dir);
            middle = onLine + off;
            // how far out its skin is round that middle (square to the line)
            float far = 0;
            foreach(var (pointS, at) in points) {
                var w = 1 - MathF.Abs(pointS - s) / window;
                if(w <= 0) continue;
                var across = at - middle;
                far += (across - dir * Vector3.Dot(across, dir)).Length() * w;
            }
            fit.Local[k] = Vector3.Transform(off, Quaternion.Inverse(turn[link])) / size[link];
            fit.Radius[k] = far / weight * TailFitSink / size[link];
        }
        fit.Ok = true;
        return fit;
    }

    /// <summary>The same made from the tail as measured on its body: at each spot what its rings before and after have there.</summary>
    internal static TailFit MakeTailFit(BodyMeasures body, BodyTube tail, string[] names, int count) {
        var fit = new TailFit { Chain = names[..count] };
        var turn = new Quaternion[count];
        var size = new float[count];
        var joint = new Vector3[count + 1];
        for(var i = 0; i < count; i++) {
            var bone = body.BoneNamed(names[i]);
            if(bone < 0 || !Matrix4x4.Decompose(body.Bones[bone].Reference, out var scale, out turn[i], out joint[i])) return fit;
            size[i] = MathF.Max(scale.Y, 1e-4f);
        }
        var start = TailLine(joint);
        var total = start[count];
        if(total < 1e-3f) return fit;
        var rings = new List<(float S, Vector3 At, float Radius)>();
        foreach(var ring in tail.Rings)
            if(ring.Radius > 0 && AlongTail(joint, start, ring.Middle.Rest, out var s)) rings.Add((s, ring.Middle.Rest, ring.Radius));
        if(rings.Count < 2) return fit;
        rings.Sort((a, b) => a.S.CompareTo(b.S));
        var spots = count * TailFitPerLink + 1;
        fit.Link = new int[spots];
        fit.Local = new Vector3[spots];
        fit.Radius = new float[spots];
        for(var k = 0; k < spots; k++) {
            var s = total * k / (spots - 1);
            var link = 0;
            while(link < count - 1 && s > start[link + 1]) link++;
            fit.Link[k] = link;
            fit.Radius[k] = float.NaN;
            if(s < rings[0].S - 0.03f || s > rings[^1].S + 0.03f) continue;   // (past its ends)
            var after = rings.FindIndex(r => r.S >= s);
            if(after < 0) after = rings.Count - 1;
            var before = Math.Max(after - 1, 0);
            var gap = rings[after].S - rings[before].S;
            var part = gap > 1e-5f ? Math.Clamp((s - rings[before].S) / gap, 0, 1) : 1;
            var dir = Vector3.Normalize(joint[link + 1] - joint[link]);
            var off = Vector3.Lerp(rings[before].At, rings[after].At, part) - PinSolver.PathPoint(joint, 0, s);
            off -= dir * Vector3.Dot(off, dir);
            fit.Local[k] = Vector3.Transform(off, Quaternion.Inverse(turn[link])) / size[link];
            fit.Radius[k] = (rings[before].Radius * (1 - part) + rings[after].Radius * part) * TailFitSink / size[link];
        }
        fit.Ok = true;
        return fit;
    }

    /// <summary>A chain's line at rest, as ChainLine has it posed: its joints (all but the last given), and on past the last
    /// to about its tip. How far along it each is.</summary>
    internal static float[] TailLine(Vector3[] joint) {
        var count = joint.Length - 1;
        joint[count] = joint[count - 1] + (joint[count - 1] - joint[count - 2]) * 0.6f;
        var start = new float[count + 1];
        for(var i = 0; i < count; i++) start[i + 1] = start[i] + Vector3.Distance(joint[i], joint[i + 1]);
        return start;
    }

    /// <summary>How far along that line a place sits: at its nearest spot on it. False: far off it - not the tail's.</summary>
    internal static bool AlongTail(Vector3[] joint, float[] start, Vector3 at, out float s) {
        var best = float.MaxValue;
        s = 0f;
        for(var i = 0; i < joint.Length - 1; i++) {
            var piece = joint[i + 1] - joint[i];
            var length = start[i + 1] - start[i];
            if(length < 1e-5f) continue;
            var u = Math.Clamp(Vector3.Dot(at - joint[i], piece) / (length * length), 0, 1);
            var d = Vector3.DistanceSquared(at, joint[i] + piece * u);
            if(d < best) { best = d; s = start[i] + length * u; }
        }
        return best < 0.15f * 0.15f;
    }

    /// <summary>The tail's skin that far along it (0 base .. 1 tip), its bones turned and sized as given (model space):
    /// its middle's offset from the bones' line, and how far out its skin is. False: no skin near there.</summary>
    internal static bool TailFitAt(TailFit fit, float t, ReadOnlySpan<Quaternion> turns, ReadOnlySpan<float> sizes, out Vector3 offset, out float radius) {
        offset = default; radius = 0;
        var spots = fit.Radius.Length;
        if(spots < 2) return false;
        var x = Math.Clamp(t, 0, 1) * (spots - 1);
        var a = Math.Min((int)x, spots - 2);
        var f = x - a;
        if(float.IsNaN(fit.Radius[a]) || float.IsNaN(fit.Radius[a + 1]) || fit.Link[a + 1] >= turns.Length) return false;
        int la = fit.Link[a], lb = fit.Link[a + 1];
        var offA = Vector3.Transform(fit.Local[a] * sizes[la], turns[la]);
        var offB = Vector3.Transform(fit.Local[a + 1] * sizes[lb], turns[lb]);
        offset = Vector3.Lerp(offA, offB, f);
        radius = fit.Radius[a] * sizes[la] * (1 - f) + fit.Radius[a + 1] * sizes[lb] * f;
        return float.IsFinite(offset.X) && radius > 0;
    }

    /// <summary>A held tail's skin where the hand is, its bones as posed now (model space). False: none known there.</summary>
    internal static unsafe bool TailFitNow(nint actor, hkaPose* pose, List<int> links, string[]? names, float t, out Vector3 offset, out float radius) {
        offset = default; radius = 0;
        if(names == null || links.Count < 2 || links.Count > 32 || TailFitFor(actor, names, links.Count) is not { } fit) return false;
        Span<Quaternion> turns = stackalloc Quaternion[links.Count];
        Span<float> sizes = stackalloc float[links.Count];
        for(var i = 0; i < links.Count; i++) {
            if(!PeekModel(pose, links[i], out var bone)) return false;
            turns[i] = Quaternion.Normalize(new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W));
            sizes[i] = bone.Scale.Y;
        }
        return TailFitAt(fit, t, turns, sizes, out offset, out radius);
    }

    /// <summary>The bend's version (UpdateReach): the tail's skin there with its links as they start (model space), and
    /// as they'd be bent by <paramref name="bend"/> shared evenly between them (as PinSolver.BendAt bends the line).</summary>
    internal static unsafe bool TailFitBent(nint actor, List<int> links, string[]? names, Dictionary<int, hkQsTransformf> starts, float t, Vector3? bend, out Vector3 offset) {
        offset = default;
        if(names == null || links.Count < 2 || links.Count > 32 || TailFitFor(actor, names, links.Count) is not { } fit) return false;
        Span<Quaternion> turns = stackalloc Quaternion[links.Count];
        Span<float> sizes = stackalloc float[links.Count];
        var share = bend is { } b ? BoneSpring.RotationOf(b / links.Count) : Quaternion.Identity;
        var turned = Quaternion.Identity;
        for(var i = 0; i < links.Count; i++) {
            if(!starts.TryGetValue(links[i], out var bone)) return false;
            turned = Quaternion.Normalize(share * turned);   // (each joint up to this link's turns it)
            turns[i] = Quaternion.Normalize(turned * new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W));
            sizes[i] = bone.Scale.Y;
        }
        return TailFitAt(fit, t, turns, sizes, out offset, out _);
    }
}
