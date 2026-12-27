using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// How a hand takes what somebody else is holding: where on it there's room beside theirs, and round what.
// (how it's held out, how it's taken from over it: RpGrip.cs)
internal static partial class GripWork {
    /// <summary>...and how whoever has it holds it out: a smoke between finger and thumb, the rest of the hand out of the way.</summary>
    internal static RpHow RpOutHow(Prop p) => p.Out != 0 && (p.Rig.Kind is "smoke" or "lipstick") ? RpHowOf(p.Type, p.Rig) with { Kind = RpHoldKind.Pinch, Upended = p.Out == 2 } : RpHowOf(p);
    /// <summary>Pinched with it the other way round: its end up out of something, taken from over it.</summary>
    private static RpGripped RpEnd(in RpHow how, RpGripped held) => how.Upended ? held with { Axis = -held.Axis } : held;

    /// <summary>...where (its own axes, off its foot), along what, and how.</summary>
    internal static (Vector3 At, Vector3 Axis, RpHow How) RpTakeHow(Prop p) {
        var (rig, held) = (p.Rig, RpHowOf(p.Type, p.Rig));
        var at = rig.Anchor;
        var how = held with { Second = true, Faces = false, Points = false, Barred = false, Flat = false, Upended = false, Turned = null, OverX = 0, OverY = 0, Pose = 0 };
        float foot = rig.Box.Length == 6 ? rig.Box[2] : 0, top = rig.Box.Length == 6 ? rig.Box[5] : at.Z + .05f;
        switch(rig.Kind) {
            // (between finger and thumb, on toward the end that burns - not so near that as to feel it)
            case "smoke":
                at.Z = Math.Clamp(at.Z + .55f * (PropScene.TipOf(p).Z - at.Z), at.Z + .014f, MathF.Max(at.Z + .014f, PropScene.TipOf(p).Z - .020f));
                return (at, Vector3.UnitZ, how with { Kind = RpHoldKind.Pinch });
            case "drink" or "shaker" when rig.Inner.Length > 0: {
                // (a stem: round the bowl over it. A neck: the neck. A handle: the cup, on its other side. Anything else: as high as it goes)
                var high = held.Kind == RpHoldKind.Pinch && held.OverX == 0 && rig.Cap.Length == 0 ? MathF.Max(at.Z, rig.Rim[2] - .032f) : rig.Cap.Length > 0 ? MathF.Min(at.Z + .105f, rig.Rim[2] - .035f) : MathF.Min(at.Z + .030f, MathF.Max(at.Z, rig.Rim[2] - .036f));
                at.Z = high;
                return (at, Vector3.UnitZ, new RpHow(RpHoldKind.Wrap, Math.Clamp(BarSips.RpRound(p, high) / p.Size, .010f, .044f), Second: true));
            }
            case "crate": at.X -= .040f; return (at, Vector3.UnitX, how);
        }
        // (on the open hand: theirs beside it)
        if(held.Kind == RpHoldKind.Palm) { at.Y += .30f * (rig.Box.Length == 6 ? rig.Box[1] : -.05f); return (at, Vector3.UnitZ, how); }
        // (whichever end of it there's more of)
        var (up, down) = (top - at.Z, at.Z - foot);
        at.Z += up >= down ? Math.Clamp(.62f * up, .012f, .085f) : -Math.Clamp(.62f * down, .012f, .085f);
        return (at, Vector3.UnitZ, how.Kind is RpHoldKind.Box or RpHoldKind.Strike or RpHoldKind.Rings or RpHoldKind.Cup ? new RpHow(RpHoldKind.Pinch, rig.Box.Length == 6 ? Math.Clamp((rig.Box[4] - rig.Box[1]) / 2, .002f, .014f) : .006f, Second: true) : how);
    }

    internal static string RpArmType(Prop p) => p.Out != 0 && (p.Rig.Kind is "smoke" or "lipstick") ? RpHoldType(p) + (p.Out == 2 ? ".up" : ".out") : RpHoldType(p);
}

internal sealed partial class PropExchanges {
    internal void Passed(long id, bool shown, float size) {
        var one = For(id);
        (one.Passed, one.SwellFrom) = (shown, size);
    }

    internal bool JustPassed(long id) => exchanges.TryGetValue(id, out var one) && one.Passed;

    /// <summary>Over to the size the new hand is used to as it takes hold anew.</summary>
    internal float Swell(Prop p) => !exchanges.TryGetValue(p.Id, out var one) || one.Slid == null || one.SwellFrom <= 0 || p.Size <= 0
        ? 1 : 1 + (one.SwellFrom / p.Size - 1) * (1 - SmoothStep(Math.Clamp(one.Slides, 0, 1)));

    internal (SlappyProps.Pose From, float Slides)? Regrip(long id, Vector3 at, Quaternion turn, Vector3 wrist, Quaternion hand, float dt) {
        if(!exchanges.TryGetValue(id, out var one)) return null;
        if(one.Passed) {
            var back = Quaternion.Inverse(hand);
            (one.Passed, one.Slides) = (false, 0);
            one.Slid = new(Vector3.Transform(at - wrist, back), Quaternion.Normalize(back * turn));
        }
        if(one.Slid is not { } from) return null;
        one.Slides += Math.Clamp(dt, 0, .1f) / .50f;
        if(one.Slides >= 1) one.Slid = null;
        return (from, one.Slides);
    }
}

internal sealed partial class PropHands {
    /// <summary>An empty hand on what somebody holds out: as that's drawn.</summary>
    private static RpOn RpTakes(RpItem item, PropScene.Taking takes) {
        var p = item.P;
        var (at, axis, how) = RpTakeHow(p);
        var (stands, turn) = item.Shown ? (item.DrawnAt, item.DrawnTurn) : (p.Grip.At, p.Grip.Turn);
        return new RpOn(stands + Vector3.Transform((at - p.Rig.Anchor) * p.Size, turn), Vector3.Transform(axis, turn), how, "take." + p.Type, p.Size, null, false, takes.Open);
    }

    /// <summary>Just come out of another hand: in this one as it was taken hold of, and from that over to how it's held - in the hand all the while,
    /// wherever that goes.</summary>
    private void RpRegrips(RpItem item, Vector3 wrist, Quaternion hand, float dt) {
        if(props.Exchanges.Regrip(item.P.Id, item.DrawnAt, item.DrawnTurn, wrist, hand, dt) is not { } grip) return;
        item.Way.Finish();
        var (from, slides) = grip;
        if(slides >= 1) return;
        var t = SmoothStep(slides);
        var turn = Quaternion.Normalize(hand * from.Turn);
        // (round as it is, a cigarette's never spun about itself on the way)
        if(item.P.Rig.Kind == "smoke") turn = Quaternion.Normalize(FromTo(Vector3.Transform(Vector3.UnitZ, item.Turn), Vector3.Transform(Vector3.UnitZ, turn)) * item.Turn);
        item.At = Vector3.Lerp(wrist + Vector3.Transform(from.At, hand), item.At, t);
        item.Turn = Quaternion.Normalize(Quaternion.Slerp(turn, item.Turn, t));
    }
}
