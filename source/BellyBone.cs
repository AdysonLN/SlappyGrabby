using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The belly bulging by the body's own bone for it: nf_bulge_a, in front of the hips, weighted from there up to the navel
// (Eve's bodies and legs have it). On the skeleton and in what's worn: that bone's moved out and grown - the spine
// (Jiggle.cs) isn't touched. Not there: the spine made wider, as ever. The bone's own physics is in the pose already by
// then: this goes on top of it.
public sealed partial class Plugin {
    internal const string BulgeBoneName = "nf_bulge_a";
    private const float BulgeOut = 0.09f;                         // (m out for an amount of 1: at 100%, all the way in, the skin comes out as far as by the spine - 3 cm)
    private const float BulgeDrop = 0.07f;                        // (...and this much of that down)
    private static readonly Vector3 BulgeGrow = new(6.6f, 4.8f, 7f);   // (how much wider / taller / deeper it gets, per metre out)
    private const float BulgeSwells = 14f, BulgeSinks = 9f;       // (a second: it goes with the strokes closer than the spine does)

    /// <summary>The belly out by <paramref name="amount"/> on its own bone. False: it hasn't one - by the spine, then.</summary>
    private unsafe bool BellyByBone(nint actor, Body body, hkaPose* pose, float amount) {
        if(!WornParts(actor).BulgeBone) return false;
        int belly = BoneIndex(body, pose, BulgeBoneName), hips = BoneIndex(body, pose, "j_kosi");
        if(belly < 0 || hips < 0 || !Read(pose, hips, out _, out var hipsTurn)) return false;
        var rest = RestTransform(pose, belly);
        var by = amount * BulgeOut;
        // (out the way the hips face - not the bone's own way: its physics swings it)
        var move = Vector3.Transform(new Vector3(0f, -BulgeDrop, 1f) * by, Quaternion.Normalize(hipsTurn * Quaternion.Inverse(RestTransform(pose, hips).Turn)));
        // (what each of the bone's own axes grows by: which way it points at rest)
        float Grow(Vector3 axis) { var way = Vector3.Transform(axis, rest.Turn); return 1f + by * Vector3.Dot(way * way, BulgeGrow); }
        var grow = new Vector3(Grow(Vector3.UnitX), Grow(Vector3.UnitY), Grow(Vector3.UnitZ));
        if(!float.IsFinite(move.X + move.Y + move.Z + grow.X + grow.Y + grow.Z)) return false;
        BellyPut(actor, pose, belly, move, grow);
        foreach(var clothes in JiggleBelow(pose, belly)) BellyPut(actor, pose, clothes, move, grow);   // (the clothes' copies of it, right on it: the same)
        return true;
    }

    private unsafe void BellyPut(nint actor, hkaPose* pose, int index, Vector3 move, Vector3 grow) {
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return;
        var start = JiggleStart(pose, index, *bone);
        var result = start;
        result.Translation.X += move.X; result.Translation.Y += move.Y; result.Translation.Z += move.Z;
        result.Scale.X *= grow.X; result.Scale.Y *= grow.Y; result.Scale.Z *= grow.Z;
        JiggleWrite(actor, pose, index, bone, start, result);
    }

    /// <summary>(As the skin's read) whether the belly can bulge by its bone: the body or legs worn follow it - their skin,
    /// or a suit in its place - and so does what's right on them: clothes that don't, it would come out through; skin next
    /// to it that doesn't (the other half of the body), it would tear off at the waist.</summary>
    internal static bool BulgeBoneWorn(SkinCloud cloud, Dictionary<ZoneKind, Dictionary<string, List<SkinVertex>>> found, out string why) {
        const float cube = 0.025f, follows = 0.1f, bare = 0.02f;
        why = "nothing worn follows it";
        var slots = new HashSet<int>();   // (it, and the clothes' copies)
        for(var i = 0; i < cloud.BoneNames.Count; i++) if(cloud.BoneNames[i].EndsWith(BulgeBoneName, StringComparison.Ordinal)) slots.Add(i);
        if(slots.Count == 0) return false;
        // (by cube: the most each piece there follows it, and whether it's skin)
        var pieces = new Dictionary<long, Dictionary<int, (float Most, bool Skin)>>();
        foreach(var byFile in found.Values)
            foreach(var list in byFile.Values)
                foreach(var v in list) {
                    var on = 0f;
                    for(var k = 0; k < v.Bones.Length; k++) if(slots.Contains(v.Bones[k])) on += v.Weights[k];
                    var key = CubeKey(v.Rest, cube);
                    if(!pieces.TryGetValue(key, out var there)) pieces[key] = there = new();
                    there[v.Model] = (there.TryGetValue(v.Model, out var had) ? MathF.Max(had.Most, on) : on, v.OwnSkin);
                }
        int spots = 0, covered = 0, torn = 0;
        foreach(var there in pieces.Values) {
            bool follow = false, skinFollows = false, stiffClothes = false, stiffSkin = false;
            foreach(var (most, own) in there.Values) {
                if(most >= follows) { follow = true; skinFollows |= own; }
                if(most < bare) { if(own) stiffSkin = true; else stiffClothes = true; }
            }
            if(!follow) continue;
            spots++;
            if(stiffClothes) covered++;
            if(stiffSkin && skinFollows) torn++;
        }
        why = $"{spots} spots follow it, {covered} of them by clothes that don't, {torn} by skin that doesn't";
        return spots >= 8 && covered * 4 < spots && torn < 3;
    }
}
