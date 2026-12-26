using System;
using System.Numerics;
using System.Runtime.InteropServices;
using SlappyProps;

namespace GrabbySlappy;

// What stands or lies there with nothing going on, yours and your pairs': worked out once, and put there again just as it was from then on (the
// game sets its bones back every frame) - as the test props are. And how far off which prop's to be seen: as far as there's something to make out.
public sealed partial class Plugin {
    private const int RpCalmAfter = 60, RpLooksAgain = 64, RpHangsFor = 300;   // (frames as it is before it's left alone; gone through all the same every so often; for what hangs off it to come to rest)
    private const float RpHandsWithin = 60;                          // (metres: what's in a hand, and the arm that has it)
    private const float RpSeenLeast = 22, RpSeenMost = 60, RpSeenBy = 300;   // (put down: so many metres for each of its length - some 4 pixels of it at 1080)
    private const int RpModelsEver = 400, RpModelsLeast = 60, RpModelsSpare = 150;   // (props with a model at once, everyone's; never fewer; what's left free for people to come)

    /// <summary>All of how it is that its own moving parts don't tell.</summary>
    internal readonly record struct RpAsIs(float Fill, float Size, float Show, float Swell, float Stands, float Straw, int Pose, int Tops, bool Ice, bool Dropped, SlappyProps.Pose Grip);
    private static RpAsIs RpIsNow(RpItem i) => new(i.P.Fill, i.P.Size, i.P.Show, RpSwell(i), i.Stands, i.StrawBy + i.P.Turns, i.P.Pose, (int)i.P.Tops, i.P.IceOn, i.Dropped, i.P.Grip);

    /// <summary>(Before the scene goes on) a real one: how long it's been there with nothing about it changing.</summary>
    private void RpCalms(RpItem item) {
        var p = item.P;
        if(!p.Placed || p.Busy || p.Making || p.Lit || p.Fly != null || p.Pack != null || p.On != null || p.Rig.Kind is "hookah" or "hose" or "rope" || item.Going || item.Spilling || !item.Near || !item.Shown || item.Over < 1 || item.There < 1 || item.PutBy >= 0 ||
           item.DrawnAt != p.Grip.At || item.DrawnTurn != p.Grip.Turn) { item.Calm = 0; return; }
        // (its parts as they were when that began: its own always; those worked out from them - a drink's level, what a bag hangs like - till it's left alone)
        var (own, made) = (p.Parts, item.DrinkParts ?? []);
        var now = RpIsNow(item);
        var same = item.Calm > 0 && now == item.CalmAs && item.CalmParts.Length == own.Length + made.Length && RpSameParts(own, item.CalmParts);
        item.CalmFor = same ? Math.Min(item.CalmFor + 1, 100000) : 0;
        // (a ribbon, a strap: swinging to itself for good, as good as - it's hung long enough)
        if(same && item.CalmFor > RpHangsFor && item.Calm <= RpCalmAfter) item.Calm = RpCalmAfter;
        if(same && (item.Calm >= RpCalmAfter || RpSameParts(made, item.CalmParts.AsSpan(own.Length)))) { if(item.Calm < 100000) item.Calm++; return; }
        if(item.CalmParts.Length != own.Length + made.Length) item.CalmParts = new Part[own.Length + made.Length];
        own.CopyTo(item.CalmParts, 0); made.CopyTo(item.CalmParts, own.Length);
        (item.CalmAs, item.Calm) = (now, 1);
    }
    private static bool RpSameParts(ReadOnlySpan<Part> a, ReadOnlySpan<Part> was) {
        var b = was[..a.Length];
        if(MemoryMarshal.AsBytes(a).SequenceEqual(MemoryMarshal.AsBytes(b))) return true;
        // (settling the last bit of the way: a tenth of a millimetre, a third of a degree)
        for(var i = 0; i < a.Length; i++) {
            var (x, y) = (a[i], b[i]);
            if(Vector3.DistanceSquared(x.Offset, y.Offset) > 1e-8f || Vector3.DistanceSquared(x.Scale, y.Scale) > 1e-6f || MathF.Abs(Quaternion.Dot(x.Turn, y.Turn)) < 1 - 4e-6f) return false;
        }
        return true;
    }
    private bool RpCalm(RpItem item) => !item.Test && item.Calm > RpCalmAfter && (renderFrame + item.P.Id) % RpLooksAgain != 0;

    /// <summary>How far off it's still something, put down: by how long it is. (A stand-in's one of the few characters there are: near by only.)</summary>
    private static float RpSeenTo(Prop p, bool loose) {
        if(!loose) return RpPlacedSeenStand;
        if(p.Rig.Box.Length != 6) return RpSeenLeast;
        var longest = MathF.Max(p.Rig.Box[3] - p.Rig.Box[0], MathF.Max(p.Rig.Box[4] - p.Rig.Box[1], p.Rig.Box[5] - p.Rig.Box[2])) * p.Size;
        return Math.Clamp(longest * RpSeenBy, RpSeenLeast, RpSeenMost);
    }

    /// <summary>How far a drink may tip in its glass before it's levelled again: nothing you could see from where you are.</summary>
    private static float RpLevelEase(Vector3 at) => CameraPosition(out var camera) ? Math.Clamp(.0006f + (Vector3.Distance(camera, at) - 5) * .0022f, .0006f, .05f) : .0006f;
}
