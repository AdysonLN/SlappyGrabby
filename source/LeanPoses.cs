using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static GrabbySlappy.LeanFingers;

namespace GrabbySlappy;

// What the props' arms ask of a hand lying on something. The palm is measured once its skin is known.
internal sealed class LeanPoses(Settings config, Grips grips, MouseOwner mouseOwner, PropFaces propFaces) {
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Who, int Side), (RpHandForm? Form, bool Skin, LeanSole Sole)> leanSoles = ByAddress.Shared<(nint Who, int Side), (RpHandForm? Form, bool Skin, LeanSole Sole)>(k => k.Who);   // (asked for from the bones too)
    /// <summary>That hand's: by its skin, once that's known.</summary>
    internal LeanSole LeanSoleFor(nint who, int side, RpHandForm? form) {
        var known = leanSoles.TryGetValue((who, side), out var had);
        if(known && (had.Skin || !LeanSkinKnown(who)) && (form == null || had.Form is { } was && was.Like(form))) return had.Sole;
        var under = LeanSkinUnder(who, side);
        if(under == null && form == null) return new LeanSole(.26f, .1f, .1f);
        ByAddress.MakeRoom(leanSoles, 48, (who, side));
        leanSoles[(who, side)] = had = (form, under != null || LeanSkinKnown(who), LeanSoleOf(under ?? LeanUnderOf(form!)));
        return had.Sole;
    }
    private bool LeanSkinKnown(nint who) => Skin(who) != null;

    /// <summary>The skin of someone's palm and the ball of their thumb, the hand open (as LeanSole has it). Null: not known.</summary>
    private List<Vector3>? LeanSkinUnder(nint who, int side) {
        if(Skin(who) is not { } cloud) return null;
        var s = SideName[side];
        if(!cloud.Rest.TryGetValue($"j_te_{s}", out var wrist) || !cloud.Rest.TryGetValue($"j_naka_a_{s}", out var middle) || !cloud.Rest.TryGetValue($"j_hito_a_{s}", out var index) || !cloud.Rest.TryGetValue($"j_ko_a_{s}", out var little)) return null;
        var palm = Vector3.Distance(middle.At, wrist.At);
        if(palm < .01f) return null;
        var x = (middle.At - wrist.At) / palm;
        var y = SafeNormal(Vector3.Cross(middle.At - wrist.At, index.At - little.At) * (side == 0 ? 1 : -1), Vector3.UnitZ);
        if(config.FlipPalm) y = -y;
        var z = SafeNormal(index.At - little.At - x * Vector3.Dot(index.At - little.At, x), Vector3.UnitZ);
        // (the lowest of each little square of it)
        var lowest = new Dictionary<(int, int), Vector3>();
        foreach(var point in cloud.Hand[side]) {
            if(point.Top != $"j_te_{s}" && point.Top != $"j_oya_a_{s}") continue;
            var off = (point.Rest - wrist.At) / palm;
            var p = new Vector3(Vector3.Dot(off, x), Vector3.Dot(off, y), Vector3.Dot(off, z));
            // (a long nail, a bracelet: not what it lies on)
            if(p.Y is < .02f or > .55f || p.X is < -.05f or > 1.25f || MathF.Abs(p.Z) > .75f) continue;
            var cell = ((int)MathF.Floor(p.X * 8), (int)MathF.Floor(p.Z * 8));
            if(!lowest.TryGetValue(cell, out var had) || p.Y > had.Y) lowest[cell] = p;
        }
        return lowest.Count < 12 ? null : lowest.Values.ToList();
    }

    // ---- where the hand goes for it

    internal static (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? LeanArm(nint who, int side, in RpArmView arm) {
        if(arm.Length < .01f || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return null;
        return (rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn), Quaternion.Normalize(rootTurn * arm.Heading), MathF.Max(rootScale.Y, .05f), side == 0 ? 1f : -1f);
    }

    internal bool LeanRoundReady(float thick, RpHandForm form, float knuckles) => grips.Ready(LeanRoundHow(thick), form, knuckles, 1, 0);

    /// <summary>Where the hand goes on the surface, and which way round.</summary>
    internal (RpGripped Hold, Vector3 Spot, Vector3 Wrist, Vector3 Fingers, Vector3 Palm, bool Anew) LeanAim(nint who, int side,
        LeanHand lean, RpHandForm form, float length, float handLength, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) b, Vector3? drawnOff) {
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var dt = Math.Clamp(lastDt, 0, .1f);
        // (their eyes on it as the hand goes there, as it's slid)
        if(!lean.Shown || mouseOwner.Owns(MouseOwner.Kind.Lean, who, side)) propFaces.Heads.LookAt(who, lean.At, lean.Shown ? .3f : 1.1f);
        var anew = !lean.Shown;
        var far = lean.EaseOnto(dt);
        // (a way to go: lifted off it, not dragged through what stands there. Coming off: off it first)
        var lift = far > .03f ? MathF.Min(.045f, (far - .03f) * .45f) : 0;
        var spot = lean.ShownAt + lean.ShownOut * lift;
        // (from one side of a thing to another: out round its edge)
        if(lean.LeftOut != Vector3.Zero && far > .004f && Vector3.Dot(lean.LeftOut, lean.Out) < .9f) {
            float a = Vector3.Dot(spot - lean.LeftAt, lean.LeftOut), c = Vector3.Dot(spot - lean.At, lean.Out);
            var least = .03f * MathF.Min(1, far / .06f);
            var way = SafeNormal(lean.LeftOut + lean.Out, lean.Out);
            if(a < least && c < least) spot += way * ((least - MathF.Max(a, c)) / MathF.Max(MathF.Min(Vector3.Dot(way, lean.LeftOut), Vector3.Dot(way, lean.Out)), .3f));
        }
        var knuckles = handLength * b.Scale;
        var bar = lean.Thick > 0;
        var hold = bar ? grips.For(LeanRoundHow(lean.Thick), form, knuckles, 1, 0) : lean.PalmHold();
        var (wrist, f, n) = bar ? hold.Hand(Own(spot - b.Shoulder), Own(lean.ShownAlong), Own(lean.ShownFingers), knuckles) : LeanWrist(Own(spot - b.Shoulder), Own(lean.ShownOut), Own(lean.ShownFingers), knuckles, LeanSoleFor(who, side, form));
        // (drawn a little off where it's posed - Customize+ and the like: there, less that)
        if(drawnOff is { } by) wrist -= Own(Vector3.Transform(by, b.Frame) * b.Scale);
        // (a little too far off, this moment: along what it's on toward you, not off it or down into it)
        var most = .97f * length * b.Scale;
        if(wrist.Length() > most) {
            var on = Own(bar ? lean.ShownAlong : lean.ShownOut);
            var off = Vector3.Dot(wrist, on);
            var across = wrist - on * off;
            var short_ = wrist * (most / wrist.Length());
            // (what keeps it on: a wall's as far off as it is, a rail too. Not got to at all yet: straight at it, as far as the arm goes)
            var stays = bar ? across.Length() : MathF.Abs(off);
            if(stays < most) {
                var rest = MathF.Sqrt(most * most - stays * stays);
                var along = bar ? across + on * (MathF.Sign(off) * rest) : on * off + across * (rest / MathF.Max(across.Length(), 1e-4f));
                short_ = Vector3.Lerp(short_, along, SmoothStep(Math.Clamp((most - stays) / (.22f * most), 0, 1)));
            }
            wrist = short_;
        }
        if(!bar) lean.ShapeShown(form);
        return (hold, spot, wrist, f, n, anew);
    }

    internal Vector3 LeanWristOf(nint who, LeanHand lean, in RpArmView arm, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) b) {
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        if(lean.Thick > 0 && (arm.Form is not { } form || !LeanRoundReady(lean.Thick, form, knuckles))) return lean.At;
        var wrist = lean.Thick > 0 ? grips.For(LeanRoundHow(lean.Thick), arm.Form!, knuckles, 1, 0).Hand(Own(lean.At - b.Shoulder), Own(lean.Along), Own(lean.Fingers), knuckles).Wrist
            : LeanWrist(Own(lean.At - b.Shoulder), Own(lean.Out), Own(lean.Fingers), knuckles, LeanSoleFor(who, b.Outward > 0 ? 0 : 1, arm.Form)).Wrist;
        return b.Shoulder + Vector3.Transform(PlacedHands.OwnSide(wrist, b.Outward), b.Frame);
    }
}
