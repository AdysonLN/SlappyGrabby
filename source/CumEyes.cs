using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// Cum on an eye: a blob or a rope landing on (or right by) one of someone's eyes shuts that eye - only that one - with a
// wince as it lands; near it, a squint. It stays shut as long as what's there stays (cleaned off or the zone changed: it
// opens again); when it doesn't stay, it opens as it fades. The game's own blink lids, one side's half of them.
internal sealed class CumEyes(Func<Settings> settings, Action<nint> touched, Action<nint, int> eyeHit) {
    private sealed class EyeCover {
        public readonly float[] Want = new float[2];    // (how shut it should be: 1 shut, less a squint - left, right)
        public readonly float[] Shown = new float[2];   // (as it is now - eased)
        public readonly double[] HitAt = { -10, -10 };  // (when it was hit last: the wince)
        public double Until = double.MaxValue;          // (open again from then - not staying)
    }

    private readonly Dictionary<nint, EyeCover> eyeCovers = ByAddress.Map<EyeCover>();
    private static readonly string[] EyeBoneNames = { "j_f_eye_l", "j_f_eye_r" };

    internal readonly record struct Eyes(float Left, float Right, double LeftAt, double RightAt, double Until);

    internal Eyes? EyesShut(nint actor) => eyeCovers.TryGetValue(actor, out var c)
        ? new Eyes(c.Want[0], c.Want[1], c.HitAt[0], c.HitAt[1], c.Until) : null;

    /// <summary>(The bone update) something of the cum landed on someone's skin here: an eye there shut, or squinting.
    /// <paramref name="measured"/>: met on their measured surface - the eyes taken as that has the face.</summary>
    internal void CumEyeHit(nint actor, Vector3 at, bool measured) {
        touched(actor);   // (a pair's: something's on them again - CumKeepSync.cs)
        if(!settings().CumEyeClose || actor == 0 || DrawnLalafell(actor)) return;
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootSize)) return;
        var size = MathF.Max(rootSize.Y, 0.3f);
        var now = clock.Elapsed.TotalSeconds;
        for(var side = 0; side < 2; side++) {
            if(!EyeAt(actor, side, rootAt, rootTurn, rootSize, measured, out var eye)) continue;
            var far = Vector3.Distance(eye, at) / size;
            // (right on it: shut; a little off: a squint, less the further - past 3.5 cm nothing)
            var shut = far < 0.016f ? 1f : far < 0.035f ? 0.75f * (1f - (far - 0.016f) / 0.019f) + 0.25f : 0f;
            if(shut <= 0f) continue;
            if(!eyeCovers.TryGetValue(actor, out var c)) {
                if(eyeCovers.Count > 32) return;
                eyeCovers[actor] = c = new EyeCover();
            }
            c.Want[side] = MathF.Max(c.Want[side], shut);
            c.HitAt[side] = now;
            eyeHit(actor, side);   // (a pair's, cleaned off here before: shut again - CumKeepSync.cs)
            // (staying: shut till it's cleaned off; not: as long as the piece lies there)
            c.Until = CumStays ? double.MaxValue : now + 9;
        }
    }

    /// <summary>Where one of their eyes is (world): the face's eye bone, in the body's space, out to the world.</summary>
    private unsafe bool EyeAt(nint actor, int side, Vector3 rootAt, Quaternion rootTurn, Vector3 rootSize, bool measured, out Vector3 at) {
        at = default;
        var pose = FacePose(actor);
        if(pose == null) return false;
        var index = FaceBone(pose, EyeBoneNames[side]);
        if(!PeekModel(pose, index, out var t)) return false;
        if(measured) t = PovUnhidden(pose, index, t);   // (as HungShift has the face)
        var eye = new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z);
        var body = Pose(actor, out _);
        if(measured && body != null) eye = Vector3.Transform(eye, HungShift(BodyFor(actor), body, pose));
        at = rootAt + Vector3.Transform(eye * rootSize, rootTurn);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>Everyone's covered eyes cleared (cleaned up, a new zone) - or just this one's.</summary>
    internal void ClearCumEyes(nint only = 0) {
        if(only == 0) { foreach(var c in eyeCovers.Values) c.Until = 0; return; }
        if(eyeCovers.TryGetValue(only, out var mine)) mine.Until = 0;
    }

    /// <summary>A pair's eyes, as shut as theirs are by it on their own screen (as far as Cum on an eye lets them here).</summary>
    internal void KeptSyncEyes(nint actor, float left, float right) {
        if(left <= 0 && right <= 0) { ClearCumEyes(actor); return; }
        if(!settings().CumEyeClose) return;
        if(!eyeCovers.TryGetValue(actor, out var c)) {
            if(eyeCovers.Count > 32) return;
            eyeCovers[actor] = c = new EyeCover();
        }
        c.Want[0] = left;
        c.Want[1] = right;
        c.Until = double.MaxValue;
    }

    /// <summary>(The bone update, last of the faces) each covered eye shut as far as it should be - eased shut fast, opened
    /// slowly; a wince as it's hit.</summary>
    internal unsafe void ApplyCumEyes() {
        if(eyeCovers.Count == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        List<nint>? gone = null;
        foreach(var (actor, c) in eyeCovers) {
            if(!Presence.Has(actor) || !settings().Enabled) { (gone ??= new()).Add(actor); continue; }
            var open = now > c.Until || !settings().CumEyeClose;
            // (drawn as a Lalafell now: open at once - shut again once they aren't, if it still should be)
            if(KeptLeftOut(actor)) { c.Shown[0] = c.Shown[1] = 0f; if(open) (gone ??= new()).Add(actor); continue; }
            var any = false;
            var amount = new float[2];
            for(var side = 0; side < 2; side++) {
                if(open) c.Want[side] = 0f;
                var want = c.Want[side];
                // (the wince: squeezed shut a moment as it lands, whatever it settles to)
                var since = now - c.HitAt[side];
                if(!open && since < 0.45) want = MathF.Max(want, since < 0.08 ? 1f : 1f - (float)((since - 0.08) / 0.37) * (1f - want));
                var tau = want > c.Shown[side] ? 0.04f : 0.6f;
                c.Shown[side] += (want - c.Shown[side]) * (1f - MathF.Exp(-dt / tau));
                amount[side] = c.Shown[side];
                any |= c.Shown[side] > 0.002f || want > 0f;
            }
            if(!any) { (gone ??= new()).Add(actor); continue; }
            if(!FarFromCamera(actor)) ShutEyes(actor, amount);
        }
        if(gone != null) foreach(var a in gone) eyeCovers.Remove(a);
    }
}
