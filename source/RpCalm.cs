using System;
using System.Numerics;
using System.Runtime.InteropServices;
using FFXIVClientStructs.Havok.Animation.Rig;
using SlappyProps;

namespace GrabbySlappy;

// What stands or lies there with nothing going on, yours and your pairs': worked out once, and put there again just as it was from then on (the
// game sets its bones back every frame) - as the test props are.
internal sealed class PropCalm(Props props, PropModels models, LooseModels loose) {
    internal const int After = 60;                         // (frames as it is before it's left alone)
    private const int LooksAgain = 64, HangsFor = 300;     // (gone through all the same every so often; for what hangs off it to come to rest)

    private int now;
    /// <summary>How many were left alone, the last frame.</summary>
    internal int LeftAlone { get; private set; }

    /// <summary>(Before the scene goes on) which of them lie there as they have for a while: nothing's worked out for those.</summary>
    internal void Step() {
        (LeftAlone, now) = (now, 0);
        foreach(var item in props.All) {
            if(!item.Test) { if(item.P.Still) item.P.Still = false; Calms(item); continue; }
            var p = item.P;
            item.Calm = p.Placed && !p.Busy && !p.Making && !p.Lit && p.Fly == null && p.Pack == null && !item.Going && !item.Spilling && item.Shown && item.Way.Over >= 1 && item.There >= 1 && item.DrawnAt == p.Grip.At && item.DrawnTurn == p.Grip.Turn ? Math.Min(item.Calm + 1, 1000) : 0;
            p.Still = item.Calm > 45;
        }
    }
    /// <summary>As it was put, once: to know it again.</summary>
    internal unsafe void Keep(RpItem item, nint model) {
        item.CalmModel = 0;
        if(item.Calm < 20 || item.Bones.Length < 1 || PlainModels.RpIsPlain(model)) return;
        var pose = ModelPose(model, out var skeleton); if(pose == null || skeleton == null || pose->ModelInSync == 0) return;
        if(item.CalmBones.Length != item.Bones.Length) item.CalmBones = new FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf[item.Bones.Length];
        for(var i = 0; i < item.Bones.Length; i++) { var at = item.Bones[i]; if(at < 0 || at >= pose->ModelPose.Length) return; item.CalmBones[i] = pose->ModelPose.Data[at]; }
        (item.CalmModel, item.CalmAt) = (model, skeleton->Transform.Position);
    }
    /// <summary>Put there again just as it was, nothing worked out for it: the game sets its bones back every frame (seen: none was ever left as it was).
    /// False: it's not as it was - another model, another place.</summary>
    internal unsafe bool PutBack(RpItem item) {
        if(item.CalmModel == 0) return false;
        var model = models.ModelOf((nint)item.P.Owner, item.Slot); if(model != item.CalmModel || loose.RpModelBefore((nint)item.P.Owner, item.Slot) != 0) return false;
        var pose = ModelPose(model, out var skeleton); if(pose == null || skeleton == null || Skeletons.Of(pose) != item.Rig) return false;
        if((Vector3)skeleton->Transform.Position != item.CalmAt || !ModelShown(model) || item.CalmBones.Length != item.Bones.Length || item.Bones.Length == 0) return false;
        // (the first the way it's always done: the pose is up to date after that, and the rest go straight in)
        var first = BoneAt(pose, item.Bones[0], hkaPose.PropagateOrNot.DontPropagate); if(first == null || pose->ModelInSync == 0) return false;
        *first = item.CalmBones[0]; var into = pose->ModelPose.Data; var count = pose->ModelPose.Length;
        for(var i = 1; i < item.Bones.Length; i++) { var at = item.Bones[i]; if(at < count) into[at] = item.CalmBones[i]; }
        LooseModels.LoosePosed(model); now++;
        return true;
    }

    private RpItem.AsIs IsNow(RpItem i) => new(i.P.Fill, i.P.Size, i.P.Show, props.Exchanges.Swell(i.P), i.Stands, i.StrawBy + i.P.Turns, i.P.Pose, (int)i.P.Tops, i.P.IceOn, i.Dropped, i.P.Grip);

    /// <summary>(Before the scene goes on) a real one: how long it's been there with nothing about it changing.</summary>
    private void Calms(RpItem item) {
        var p = item.P;
        if(!p.Placed || p.Busy || p.Making || p.Lit || p.Fly != null || p.Pack != null || p.On != null || p.Rig.Kind is "hookah" or "hose" or "rope" || props.Games.Of(item)?.Stirs(item) == true || item.Going || item.Spilling || !item.Near || !item.Shown || item.Way.Over < 1 || item.There < 1 || item.PutBy >= 0 ||
           item.DrawnAt != p.Grip.At || item.DrawnTurn != p.Grip.Turn) { item.Calm = 0; return; }
        // (its parts as they were when that began: its own always; those worked out from them - a drink's level, what a bag hangs like - till it's left alone)
        var (own, made) = (p.Parts, item.DrinkParts ?? []);
        var now = IsNow(item);
        var same = item.Calm > 0 && now == item.CalmAs && item.CalmParts.Length == own.Length + made.Length && SameParts(own, item.CalmParts);
        item.CalmFor = same ? Math.Min(item.CalmFor + 1, 100000) : 0;
        // (a ribbon, a strap: swinging to itself for good, as good as - it's hung long enough)
        if(same && item.CalmFor > HangsFor && item.Calm <= After) item.Calm = After;
        if(same && (item.Calm >= After || SameParts(made, item.CalmParts.AsSpan(own.Length)))) { if(item.Calm < 100000) item.Calm++; return; }
        if(item.CalmParts.Length != own.Length + made.Length) item.CalmParts = new Part[own.Length + made.Length];
        own.CopyTo(item.CalmParts, 0); made.CopyTo(item.CalmParts, own.Length);
        (item.CalmAs, item.Calm) = (now, 1);
    }
    private static bool SameParts(ReadOnlySpan<Part> a, ReadOnlySpan<Part> was) {
        var b = was[..a.Length];
        if(MemoryMarshal.AsBytes(a).SequenceEqual(MemoryMarshal.AsBytes(b))) return true;
        // (settling the last bit of the way: a tenth of a millimetre, a third of a degree)
        for(var i = 0; i < a.Length; i++) {
            var (x, y) = (a[i], b[i]);
            if(Vector3.DistanceSquared(x.Offset, y.Offset) > 1e-8f || Vector3.DistanceSquared(x.Scale, y.Scale) > 1e-6f || MathF.Abs(Quaternion.Dot(x.Turn, y.Turn)) < 1 - 4e-6f) return false;
        }
        return true;
    }
    internal bool Is(RpItem item) => !item.Test && item.Calm > After && (renderFrame + item.P.Id) % LooksAgain != 0;
}
