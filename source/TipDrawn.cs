using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The shaft's tip as it's really drawn. The bone update reads the bones before Customize+ (and the like) scale them, so
// a profile making the penis longer / bigger had the cum come out where the tip would be without it. Every frame the UI
// reads the shaft's end as drawn and compares it with what the bone update read: that difference (and how much longer it
// is) is added to the bone update's tip next frame.
public sealed partial class Plugin {
    [ThreadStatic] private static bool inBoneUpdate;   // (inside the bone update, on its thread - the UI may be the same thread)
    internal static bool OnBoneThread => inBoneUpdate;

    // (root space - the shaft's end as the bone update read it, its length, when)
    private readonly ConcurrentDictionary<nint, (Vector3 End, float Length, double At)> tipPosed = ByAddress.Shared<(Vector3 End, float Length, double At)>();
    private readonly ConcurrentDictionary<nint, (Vector3 Delta, float Ratio)> tipFixes = ByAddress.Shared<(Vector3 Delta, float Ratio)>();

    /// <summary>A pair whose plugin didn't send that setting (an older one): theirs is off - never yours put on them. Not a
    /// pair (GPose's actors, your copy): yours, as ever.</summary>
    private bool PairSentNone(nint actor) => !Client.IsGPosing && actor != (SelfActor()?.Address ?? 0) && RemoteFor(actor) != null;

    /// <summary>(Every frame, UI) each shaft read by the bone update lately: how far off that is from how it's drawn.</summary>
    private void UpdateTipFixes() {
        var now = clock.Elapsed.TotalSeconds;
        foreach(var (actor, posed) in tipPosed) {
            if(now - posed.At > 1.0 || !ObjectAlive(actor)) { tipPosed.TryRemove(actor, out _); tipFixes.TryRemove(actor, out _); continue; }
            if(!ShaftEndDrawn(actor, out var end, out var length) || posed.Length < 0.01f) continue;
            var delta = end - posed.End;
            var ratio = Math.Clamp(length / posed.Length, 0.3f, 4f);
            if(delta.Length() > 0.6f) continue;   // (a jump - posed another way between: not this)
            var was = tipFixes.TryGetValue(actor, out var old) ? old : (Delta: delta, Ratio: ratio);
            tipFixes[actor] = (Vector3.Lerp(was.Delta, delta, 0.5f), was.Ratio + (ratio - was.Ratio) * 0.5f);
        }
    }

    /// <summary>The shaft's end as drawn (root space) and its length - the same chain the tip is worked out on.</summary>
    private bool ShaftEndDrawn(nint actor, out Vector3 end, out float length) {
        end = default; length = 0;
        if(PenisZone < 0 || ZoneDef.All[PenisZone].Chains is not { Length: > 0 } chains) return false;
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = BodyFor(actor);
        var order = PenisModeOf(actor) == PenisFlaccid && chains.Length > 1 ? new[] { chains[1], chains[0] } : chains;
        foreach(var chain in order) {
            var points = new List<Vector3>();
            foreach(var name in chain) { if(!ModelPoint(actor, body, name, out var p)) break; points.Add(rootAt + Vector3.Transform(p * rootScale, rootTurn)); }
            if(points.Count < 2) continue;
            for(var i = 1; i < points.Count; i++) length += Vector3.Distance(points[i - 1], points[i]);
            if(length < 0.01f || !ShaftCurveAt(points, 1f, out var at, out _)) { length = 0; continue; }
            end = Vector3.Transform(at - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            return float.IsFinite(end.X + end.Y + end.Z);
        }
        return false;
    }
}
