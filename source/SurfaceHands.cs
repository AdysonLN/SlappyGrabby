using System;
using System.Collections.Generic;
using System.Numerics;
using static GrabbySlappy.LeanFingers;

namespace GrabbySlappy;

public sealed partial class Plugin {
    /// <summary>What a body that leans on them, or sways, is told of the rest (StandingBody).</summary>
    private unsafe StandingBody MakeStandingBody() => new(remotes, leans, tipsiness, crouching, passedOut, scene, overlay, new() {
        Me = () => SelfActor()?.Address ?? 0, Pair = RemoteFor, Leashed = leashes.LeashedBy, Busy = CrowdBusy, Kissed = kissing.InPose, Carried = scene.InCarryPose,
        Phones = phoneWeight.ContainsKey, AtLips = propHands.RpAtLips, Holds = () => HandBusy(0) || HandBusy(1), Looks = () => Environment.TickCount64 - leanView.LastLook < 500, Slides = () => leans.Slid == (SelfActor()?.Address ?? 0) ? leans.LeanSide() : -1,
        Lies = (who, side) => propHands.RpArmOf(who, side) is { } arm && arm.Weight > .45f && arm.Type.StartsWith("lean", StringComparison.Ordinal),
        Leg = (who, side) => legHandles.LegWanted(who, side), LegsBack = () => legHandles.ResetPoses(), LegDragged = () => legHandles.FootDragged(), TakeStance = stances.Take,
        HeelsLift = stances.HeelsLiftModel, Skin = leanView.LeanSkinOf, Posed = kissBones.KissDone,
    }, () => RpClock);

    /// <summary>How far each finger closes before it's on something. points, facing: in the hand's own frame (x along the fingers, y out of the palm,
    /// z to the thumb), in palm lengths.</summary>
    internal static float[] LeanFingers(RpHandForm hand, Vector3[] points, Vector3[] facing) {
        if(points.Length < 12) return LeanHand.Flat();
        var bends = LeanHand.Loose();
        var near = new List<int>();
        // (seen: there's something to go by there)
        bool On(Vector3 at, out bool seen, float skin = RpHandForm.Skin) {
            seen = false;
            var best = -1;
            var least = .20f;
            foreach(var i in near) { var d = Vector3.DistanceSquared(points[i], at); if(d < least) (least, best) = (d, i); }
            if(best < 0) return false;
            var off = at - points[best];
            var up = Vector3.Dot(off, facing[best]);
            // (over a place that's seen: by its facing. Past the last of them: by how near it is)
            seen = least - up * up < .026f;
            return seen ? up < skin : least < skin * skin;
        }
        for(var f = 1; f < 5; f++) {
            var root = hand.Root[f];
            float reach = hand.Part[f, 0] + hand.Part[f, 1] + hand.Part[f, 2] + .25f, swing = LeanFan[f];
            near.Clear();
            for(var i = 0; i < points.Length; i++) if(MathF.Abs(points[i].Z - root.Z - MathF.Max(0, points[i].X - root.X) * MathF.Tan(swing * MathF.PI / 180)) < .42f && Vector3.DistanceSquared(points[i], root) < reach * reach) near.Add(i);
            var blind = false;                                   // (its tip's where nothing was seen: what's behind something - it doesn't go feeling about there)
            bool Touches(float a, float b, float c, int from) {
                for(var part = from; part < 3; part++) {
                    Vector3 one = RpFingerAt(hand, f, a, b, c, swing, part), two = RpFingerAt(hand, f, a, b, c, swing, part + 1);
                    for(var k = 1; k <= 3; k++) { if(On(Vector3.Lerp(one, two, k / 3f), out var seen)) return true; blind = !seen; }
                }
                return false;
            }
            // (from open, one joint after another, each till it's there)
            float first = -14, middle, last;
            var on = false;
            for(; first < 56; first += 2.5f) { if(Touches(first, first + 5, first + 8, 0)) { on = true; break; } if(blind && first > 16) break; }
            first = MathF.Max(first - 2.5f, -14);
            bool there = false, lost = false;                // (lost: past the last that's seen of it, it may go on: hardly bent)
            for(middle = first + 5; middle < first + 82; middle += 3) { if(Touches(first, middle, middle + (middle - first) * .4f, 1)) { there = true; break; } if(blind && middle > first + 14) { lost = true; break; } }
            middle = there ? MathF.Max(middle - 3, first + 2) : first + (lost ? 14 : 34);
            var tip = false;
            for(last = middle + 2; last < middle + 46; last += 4) { if(Touches(first, middle, last, 2)) { tip = true; break; } if(blind && last > middle + 6) { lost = true; break; } }
            last = tip ? MathF.Max(last - 4, middle) : middle + (lost ? 7 : 16);
            if(!on && !there && !tip && !lost) continue;                  // (nothing there: loose)
            (bends[f * 3 - 2], bends[f * 3 - 1], bends[f * 3]) = (first, middle, last);
        }
        near.Clear();
        for(var i = 0; i < points.Length; i++) if(Vector3.DistanceSquared(points[i], hand.Root[0]) < 1.6f) near.Add(i);
        for(var rise = -24f; rise <= 34; rise += 3) {
            var (one, two) = LeanThumb(rise);
            var knee = hand.Root[0] + one * hand.Part[0, 0];
            // (its ball lies on it anyway: by its end)
            if(!On(knee + two * hand.Part[0, 1] * .4f, out _, .07f) && !On(knee + two * hand.Part[0, 1], out _, .07f)) continue;
            bends[0] = MathF.Max(rise - 3, -24);
            break;
        }
        return bends;
    }

    /// <summary>(As it's posed) the elbow's way, turned up and out as far as keeps the forearm off what the hand lies on: a high bar's edge, a table you're
    /// low at. All in the body's own space.</summary>
    private Vector3 LeanElbow(nint who, int side, Body body, PoseView pose, Vector3 spot, Vector3 pole) {
        if(leans.At(who, side) is not { } lean || !Root(who, out var rootAt, out var rootTurn, out var rootScale) ||
           ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out var collar)) return pole;
        var line = spot - now.Shoulder;
        var want = lean.Elbow;
        if(want == 0 && lean.Thick <= 0 && line.Length() > .01f && !lean.Going) {
            // The same lengths and fold as the arm about to be posed, after the collar has lifted.
            var hang = HangOf(now, collar);
            var placed = Ape.Posing.ArmPlacer.Bend(arm, hang, spot, pole, Quaternion.Identity);
            if(!placed.Found) return pole;
            // A hint nearly along the arm leaves the choice of side to APE. Swing from that side too.
            pole = SafeNormal(placed.Arm.Off, pole);
            float length = hang.Upper + hang.Fore, scale = MathF.Max(rootScale.Y, .05f);
            var back = Quaternion.Inverse(rootTurn);
            Vector3 on = Vector3.Transform(lean.At - rootAt, back) / rootScale, out_ = Vector3.Transform(lean.Out, back), way = Vector3.Transform(lean.Way, back);
            // (from its front edge on)
            var edge = MathF.Max(.02f, (lean.Keep - LeanClear * scale) / scale);
            float Into(float degrees) {
                var bent = placed.Arm.Swung(arm, degrees);
                var deep = 0f;
                for(var i = 0; i <= 8; i++) {
                    var p = Vector3.Lerp(bent.Elbow, bent.Wrist, i / 9f);
                    if(MathF.Abs(lean.Out.Y) > .5f && Vector3.Dot(on - p, way) > edge + .02f) continue;
                    deep = MathF.Max(deep, (.038f - .012f * i / 9) * length / HandPlace.Arm - Vector3.Dot(p - on, out_));
                }
                return deep;
            }
            var least = Into(0);
            if(least > .002f) {
                for(var degrees = 9; degrees <= 81; degrees += 9) {
                    var deep = Into(degrees);
                    if(deep < least - .001f) (least, want) = (deep, degrees * MathF.PI / 180);
                    if(deep < .002f) break;
                }
            }
        }
        lean.SwingBy((want - lean.Swing) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9)));
        return MathF.Abs(lean.Swing) < .003f ? pole : ElbowSwung(pole, line, lean.Swing, arm.Left ? 1 : -1);
    }
}
