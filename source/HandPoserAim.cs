using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Where the palm goes, by what's held.
// ---------------------------------------------------------------- breast / butt grips, from the example poses
// (example poses: a character grabbing herself). Stored for the LEFT part
// (mirrored for the right one) in the body frame: X = the body's left, Y = up, Z = forward. The palm's spot is
// measured from the part's bone in spine lengths (j_kosi to j_kubi), so it fits any size.
// Joints: each finger joint's direction in the hand frame (F, N, S) of a right hand (mirrored for the left).
internal sealed record PartGrip(float Width, Vector3 Offset, Vector3 Palm, Vector3 Fingers, Vector3 OthersFingers,
    (string Joint, string Next, Vector3 Way)[] Joints, Vector3 Elbow);   // Elbow: which way it bends (body frame), on yourself

internal sealed unsafe partial class HandPoser {
    private const bool ChooseGripTurn = true;   // (false: top and underneath as on a pair)

    // Both bodies have been prepared on the UI thread by now.
    internal void PrepareGrip(HandHold hold) {
        if(ChooseGripTurn && hold.Stroking && hold.Grip.GripFrom is 1 or 2) obstacles.PrepareGrip(hold);
    }

    /// <summary>The penis grip made for where the arm comes from - so it holds it as a hand would from in front, behind,
    /// the side, above or below, either hand, theirs or your own. A hand wraps a rod across its palm: the hand points on
    /// the way the forearm comes (square to the shaft - the fingers go round it), the palm against its side, the thumb
    /// along it - toward the tip when the arm reaches in from the base's side (your own, or from behind), toward the base
    /// when it reaches in from the tip's side (in front) - and the hand a little slanted that way, more the more the arm
    /// runs along the shaft. Returns the palm's side of the shaft (out from its middle), its facing and the fingers' way
    /// (your model space); false: off (the one grip as it came from the animation).</summary>
    private bool ShaftGripFromArm(HandHold hold, int side, Vector3 shaftAt, Vector3 z, Vector3 x, Vector3 y, Vector3 shoulder,
        out Vector3 radial, out Vector3 palmFace, out Vector3 fingerWay, GripArc? arc = null) {
        radial = palmFace = fingerWay = default;
        if(!AdaptiveGrip(hold)) return false;
        var reach = shaftAt - shoulder;
        if(reach.LengthSquared() < 1e-8f) return false;
        var a = Vector3.Normalize(reach);
        var az = Vector3.Dot(a, z);
        // the way the hand points (square to the shaft): on from the shoulder - reaching right along it, over the top
        var across = a - z * az;
        var down = SafeNormal(-y - z * Vector3.Dot(-y, z), -y);
        var hand = SafeNormal(across + down * 0.2f, down);
        var handed = side == 1 ? 1f : -1f;
        var sideways = Vector3.UnitX - z * Vector3.Dot(Vector3.UnitX, z);   // (your left-right, square to the shaft)
        var slant = Math.Clamp((float.IsNaN(hold.Grip.GripTilt) ? config.PenisGripTilt : hold.Grip.GripTilt) + 10f * MathF.Abs(az), 0f, 30f) * MathF.PI / 180;   // (more and the fingers lie along it: no wrap)
        // where round the shaft the hand is: eased there, never jumped - the arm moving (or the shoulder going over the
        // shaft's line, where that way swings right round) slid the hand round it, not flipped it to the other side
        var wantAround = MathF.Atan2(Vector3.Dot(hand, y), Vector3.Dot(hand, x));
        if(!arc.HasValue || !hold.Grip.GripAroundKnown) hold.Grip.Search?.Forget();
        if(hold.Grip.GripFrom is 1 or 2) {
            // (over the top: the palm faces down onto it - the fingers across it, curling round its far side; underneath: up)
            var thumbNow = arc.HasValue ? (hold.Grip.ThumbToBase ? -1 : 1) : (hold.Grip.GripThumb != 0 ? hold.Grip.GripThumb : 1);
            var fingersAcross = handed * thumbNow * (hold.Grip.GripFrom == 1 ? -1f : 1f);
            float? before = null;   // (zero can be a full turn too, when the side grip is already there)
            if(hold.Grip.GripAroundKnown) {
                if(arc.HasValue) {
                    if(hold.Grip.GripAroundThumb == thumbNow && hold.Grip.Search?.ChangedFrom(hold.Grip.GripFrom) != true)
                        before = hold.Grip.GripTurn;
                } else {
                    before = hold.Grip.GripAround - wantAround;
                    while(before > MathF.PI) before -= MathF.Tau;
                    while(before < -MathF.PI) before += MathF.Tau;
                }
            }
            var toward = TurnToGrip(wantAround, fingersAcross, before ?? 0);
            hold.Grip.GripTurn = arc is { } fit ? GripRoom(fit, x, y, z, wantAround, toward, before, thumbNow, slant) : 0f;
            // A pair's grip and the starting turn for a measured grasp keep the original 45 degrees.
            wantAround += arc.HasValue ? hold.Grip.GripTurn : Math.Clamp(toward, -MathF.PI / 4, MathF.PI / 4);
            if(arc is { } placed) GripDirections(x * MathF.Cos(wantAround) + y * MathF.Sin(wantAround), x, z * thumbNow, handed, slant, out placed.Solve.FacePosed, out _);
            // (the thumb's end changed - the hand turned over to its own side: the turn-over swings the palm round, so
            // the way round the shaft goes there at once - not a second, slower swing on top of it)
            if(hold.Grip.GripAroundThumb != thumbNow) { hold.Grip.GripAround = wantAround; hold.Grip.GripAroundKnown = true; hold.Grip.GripAroundThumb = thumbNow; }
        } else hold.Grip.GripTurn = 0;
        var now = DateTime.UtcNow;
        if(!hold.Grip.GripAroundKnown) { hold.Grip.GripAround = wantAround; hold.Grip.GripAroundKnown = true; }
        else {
            var dt = Math.Clamp((float)(now - hold.Grip.GripAt).TotalSeconds, 0f, 0.1f);
            var diff = wantAround - hold.Grip.GripAround;
            while(diff > MathF.PI) diff -= 2 * MathF.PI;
            while(diff < -MathF.PI) diff += 2 * MathF.PI;
            var step = diff * (1 - MathF.Exp(-dt * 6f));
            var most = 2.5f * dt;   // (about 140 degrees a second at most)
            hold.Grip.GripAround += Math.Clamp(step, -most, most);
        }
        hold.Grip.GripAt = now;
        hand = SafeNormal(x * MathF.Cos(hold.Grip.GripAround) + y * MathF.Sin(hold.Grip.GripAround), hand);
        // the thumb's end of it - whichever puts each hand on its own side when reaching up to it (kneeling, from below):
        // the right hand's palm toward your left, the left's toward your right - as long as the hand's line has a side to
        // go by. Else (standing, reaching down to it) toward where the arm reaches - the other end there bent the wrist
        // right back. Chosen as the grab starts; changed only when it has been the wrong one a moment (you knelt down
        // holding it) - and then turned over smoothly, never flipped
        // (the index finger's side of a hand is along cross(fingers, palm) on a right hand, the other way on a left)
        var lean = 0f;
        if(a.Y > -0.6f && sideways.Length() > 0.5f)
            lean = Vector3.Dot(Vector3.Cross(z * handed, hand), Vector3.Normalize(sideways)) * handed;
        var wanted = MathF.Abs(lean) > 0.2f ? (lean > 0 ? 1 : -1) : 0;
        if(hold.Stroking) {
            // (a hand DPS: the thumb's end as its owner set it - toward the tip, or toward the base; changed: turned over smoothly)
            var set = hold.Grip.ThumbToBase ? -1 : 1;
            if(hold.Grip.GripThumb != set) {
                if(hold.Grip.GripThumb != 0 && hold.Grip.GripHasLast) {
                    hold.Grip.GripFlipPalm = hold.Grip.GripLastPalm;
                    hold.Grip.GripFlipFingers = hold.Grip.GripLastFingers;
                    hold.Grip.GripFlipAt = now;
                    hold.Grip.GripFlipping = true;
                }
                hold.Grip.GripThumb = set;
            }
            hold.Grip.GripWrongSince = null;
        } else if(hold.Grip.GripThumb == 0) {
            hold.Grip.GripThumb = wanted != 0 ? wanted : (az >= -0.1f ? 1 : -1);
            Log.Debug($"[grip] {(side == 1 ? "right" : "left")} hand: thumb toward the {(hold.Grip.GripThumb > 0 ? "tip" : "base")} (reach {a.X:0.00},{a.Y:0.00},{a.Z:0.00}; lean {lean:0.00})");
        } else if(wanted != 0 && wanted != hold.Grip.GripThumb && MathF.Abs(lean) > 0.4f) {
            hold.Grip.GripWrongSince ??= now;
            if((now - hold.Grip.GripWrongSince.Value).TotalSeconds > 0.4 && hold.Grip.GripHasLast) {
                hold.Grip.GripFlipPalm = hold.Grip.GripLastPalm;
                hold.Grip.GripFlipFingers = hold.Grip.GripLastFingers;
                hold.Grip.GripFlipAt = now;
                hold.Grip.GripFlipping = true;
                hold.Grip.GripThumb = wanted;
                hold.Grip.GripWrongSince = null;
                Log.Debug($"[grip] {(side == 1 ? "right" : "left")} hand: turned over to its own side (lean {lean:0.00})");
            }
        } else hold.Grip.GripWrongSince = null;
        GripDirections(hand, x, z * hold.Grip.GripThumb, handed, slant, out palmFace, out fingerWay);
        // turning over: from how it held it to the new way, over about a third of a second (the palm swings round the shaft)
        if(hold.Grip.GripFlipping) {
            var t = (float)(now - hold.Grip.GripFlipAt).TotalSeconds / 0.35f;
            if(t >= 1) hold.Grip.GripFlipping = false;
            else {
                var e = t * t * (3 - 2 * t);
                var part = Quaternion.Slerp(Quaternion.Identity, TurnFrame(hold.Grip.GripFlipFingers, hold.Grip.GripFlipPalm, fingerWay, palmFace), e);
                palmFace = SafeNormal(Vector3.Transform(hold.Grip.GripFlipPalm, part), palmFace);
                fingerWay = SafeNormal(Vector3.Transform(hold.Grip.GripFlipFingers, part), fingerWay);
            }
        }
        hold.Grip.GripLastPalm = palmFace;
        hold.Grip.GripLastFingers = fingerWay;
        hold.Grip.GripHasLast = true;
        radial = -palmFace;
        return true;
    }

    // Near a half turn, keep going round the same way through a sway.
    private static float TurnToGrip(float from, float across, float before) {
        var toward = (across > 0 ? 0f : MathF.PI) - from;
        while(toward > MathF.PI) toward -= MathF.Tau;
        while(toward < -MathF.PI) toward += MathF.Tau;
        if(MathF.Abs(toward) > 120 * MathF.PI / 180 && MathF.Abs(before) > 1e-3f && MathF.Sign(before) != MathF.Sign(toward))
            toward -= MathF.Tau * MathF.Sign(toward);
        return toward;
    }

    private static void GripDirections(Vector3 hand, Vector3 x, Vector3 thumb, float handed, float slant, out Vector3 face, out Vector3 fingers) {
        face = SafeNormal(Vector3.Cross(thumb * handed, hand), x);
        fingers = SafeNormal(hand * MathF.Cos(slant) + thumb * MathF.Sin(slant), hand);
    }

    private readonly record struct GripArc(HandSolve Solve, Vector3 At, float Outward, float Along, Vector3? Under, Matrix4x4 Undo) {
        internal Vector3 Point(Vector3 face, Vector3 fingers) => At - face * Outward - fingers * Along;
    }

    // Fit the ring first. A stroke can change its middle, its axis and its thickness in AimRoundShaft.
    private void AimDirectedGrip(HandSolve solve, Vector3? under, Matrix4x4 undo, bool placed) {
        var (set, hold, side) = (solve.Set, solve.Hold, solve.Side);
        var tube = solve.Tube.GetValueOrDefault();
        ShaftFrame(hold, set.RootTurn, tube.Dir, out var x, out var y);
        var depth = solve.OnSkin ? solve.PalmDepth : .01f * (hold.Part.Size / GripSize);
        var along = GripAlongPalm(set.Body, set.Pose, side, 2f * tube.Radius);
        var arc = new GripArc(solve, tube.At, tube.Radius + depth + config.PenisHandDistance * solve.Unit, along, under, undo);
        solve.ShaftArmGrip = ShaftGripFromArm(hold, side, tube.At, tube.Dir, x, y, solve.Shoulder,
            out var radial, out var face, out var fingers, placed ? arc : null);
        if(solve.ShaftArmGrip) {
            solve.PalmFace = face;
            solve.FingerWay = fingers;
            solve.PalmTarget = arc.Point(face, fingers);
        } else {
            var mirror = side == 0 ? -1f : 1f;
            radial = SafeNormal(x * GripOffset.X * mirror + y * GripOffset.Y, -x * mirror);
            solve.PalmFace = -radial;
            solve.PalmTarget = tube.At + radial * arc.Outward;
        }
        solve.Surface = solve.OnSkin ? tube.At + radial * tube.Radius : tube.At;
    }

    // Try the whole reach, collar included, without advancing either the arm or the grip.
    private float GripRoom(GripArc arc, Vector3 x, Vector3 y, Vector3 z, float from, float toward, float? previous, int thumb, float slant) {
        var solve = arc.Solve;
        if(MathF.Abs(toward) < 1e-4f) { solve.Hold.Grip.Search?.Forget(); return toward; }
        var (body, pose, side) = (solve.Set.Body, solve.Set.Pose, solve.Side);
        if(ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out var collar) ||
            !Read(pose, arm.Collar, out var pivot, out _) || !PalmNormal(body, pose, side, out var normal, out var along, out var centre)) {
            solve.Hold.Grip.Search?.Forget();
            return 0;
        }
        var palm = new PalmFrame(now, normal, along, centre, false);
        var hang = HangOf(now, collar);
        var rule = PutPalm.FollowRule(solve.Set.BodyUp, config.ShoulderHelp);
        (ArmHang Hang, PalmGoal Goal) Aim(float turn) {
            var angle = from + turn;
            var hand = SafeNormal(x * MathF.Cos(angle) + y * MathF.Sin(angle), x);
            GripDirections(hand, x, z * thumb, side == 1 ? 1f : -1f, slant, out var face, out var fingers);
            var point = PalmLater(arc.Point(face, fingers), face, arc.Under, arc.Undo);
            face = SafeNormal(Vector3.TransformNormal(face, arc.Undo), face);
            fingers = SafeNormal(Vector3.TransformNormal(fingers, arc.Undo), fingers);
            var goal = palm.At(point, fingers, face, solve.Hold.Arm.ElbowTwist);
            var delta = ArmPlacer.Follow(hang, pivot, point, rule, Quaternion.Identity, 1f);
            var moved = ArmPlacer.Turn(hang, pivot, delta);
            var dir = SafeNormal(ArmPlacer.Wrist(goal) - moved.Shoulder, -Vector3.UnitY);
            var bend = ElbowPole(solve, dir, Vector3.Transform(now.Elbow - now.Shoulder, delta));
            return (moved, goal with { Elbow = GripElbow(solve, dir, bend) });
        }
        PalmPlacement Try(float turn) {
            var aimed = Aim(turn);
            return obstacles.Place(arm, aimed.Hang, aimed.Goal, default, 0, pivot, out _);
        }

        static bool Fits(in PalmPlacement p, bool keeping) => p.Pose.Found && p.Miss <= .001f && p.TurnMiss <= 5 && p.Depth <= .01f &&
            (keeping ? p.Pose.Strain.Most : p.Take.Most) <= 1;

        // On a still grip SolveArm places the kept turn once, with its history.
        var before = previous ?? 0;
        var target = Aim(toward);
        if(solve.Hold.Grip.Search is { } search && search.Keep(obstacles, new(arm, target.Hang, target.Goal, pivot,
            arc.At, z, toward, solve.Hold.Grip.GripFrom, thumb))) return before;
        var full = obstacles.Place(arm, target.Hang, target.Goal, default, 0, pivot, out _);
        // A sway small enough to skip the search still counts as keeping the grip when we ask again.
        if(Fits(full, previous.HasValue && ArmObstacles.GripSearch.SameTurn(before, toward))) return toward;

        // Even when nothing fits, a sway shouldn't start the choice over from the side grip.
        var kept = before == toward ? full : Try(before);
        var start = before * toward > 0 && MathF.Abs(before) < MathF.Abs(toward) && Fits(kept, true) ? before : 0f;
        var best = kept;
        var turnBest = before;
        if(ArmPlacer.Prefer(best, full)) { best = full; turnBest = toward; }
        var far = toward;
        const int steps = 8;
        for(var i = steps - 1; i >= 0; i--) {
            var turn = start + (toward - start) * i / steps;
            var tried = turn == before ? kept : Try(turn);
            if(Fits(tried, i == 0 && start != 0)) {
                for(var j = 0; j < 4; j++) {
                    var half = (turn + far) * .5f;
                    if(Fits(Try(half), false)) turn = half;
                    else far = half;
                }
                return turn;
            }
            if(ArmPlacer.Prefer(best, tried)) { best = tried; turnBest = turn; }
            far = turn;
        }
        return turnBest;
    }

    /// <summary>The grip's frame round the shaft (x: across it, y: its "up" side, z: along it), carried from the
    /// penis's rest direction (out front, a bit down) by the turn to where it points now - so it never flips, even
    /// pointing straight up (crossing with the body's up would fall apart there).</summary>
    internal void ShaftFrame(HandHold hold, Quaternion rootTurn, Vector3 z, out Vector3 x, out Vector3 y) {
        var toMine = Quaternion.Inverse(rootTurn);
        var targetTurn = testToy.ShaftOf(hold.Actor) is { } toy ? toy.Turn : Root(hold.Actor, out _, out var t, out _) ? t : rootTurn;
        var restZ = SafeNormal(Vector3.Transform(Vector3.Transform(new Vector3(0, -0.35f, 1), targetTurn), toMine), Vector3.UnitZ);
        var up = Vector3.Transform(Vector3.Transform(Vector3.UnitY, targetTurn), toMine);
        var restX = SafeNormal(Vector3.Cross(up, restZ), Vector3.UnitX);
        x = SafeNormal(Vector3.Transform(restX, FromTo(restZ, z)), restX);
        x = SafeNormal(x - z * Vector3.Dot(x, z), restX);
        y = Vector3.Cross(z, x);
    }

    // ---------------------------------------------------------------- the penis grip, taken from an example
    // animation (frame 15, right hand); mirrored for the left hand.
    // Penis frame: Z = base to tip, X = body up x Z (sideways), Y = Z x X. Hand frame: F = wrist to middle knuckle,
    // N = out of the palm, S = N x F.
    private const float GripAlong = 0.279f;
    internal const float GripMin = 0.05f, GripMax = 1.15f;                     // how far the hand can stroke (past 1: the tip end)                                   // palm centre along the shaft (0 base, 1 tip)
    private static readonly Vector2 GripOffset = new(-0.0262f, 0.0136f);      // palm centre off the shaft (X, Y), metres
    internal const float GripSize = 0.954f;                                    // that character's size
    private static readonly Vector3 GripPalm = new(0.97f, 0.229f, 0.082f);    // palm facing (X, Y, Z)
    private static readonly Vector3 GripFingers = new(0.187f, -0.919f, 0.346f); // fingers (X, Y, Z)

    private static readonly PartGrip BreastGrip = new(0.4533f,
        new(0.1699f, -0.1192f, 0.4197f), new(-0.416f, 0.54f, -0.731f), new(-0.671f, 0.361f, 0.648f),
        new(0f, 1f, 0f),   // someone else's: your fingers point up her chest (you're in front of her)
        new (string, string, Vector3)[] {
            ("j_hito_a", "j_hito_b", new(0.721f, 0.653f, 0.231f)), ("j_hito_b", "iv_hito_c", new(0.266f, 0.959f, 0.103f)),
            ("j_naka_a", "j_naka_b", new(0.729f, 0.649f, 0.218f)), ("j_naka_b", "iv_naka_c", new(0.265f, 0.963f, 0.054f)),
            ("j_kusu_a", "j_kusu_b", new(0.738f, 0.647f, 0.19f)), ("j_kusu_b", "iv_kusu_c", new(0.242f, 0.969f, -0.053f)),
            ("j_ko_a", "j_ko_b", new(0.721f, 0.673f, 0.162f)), ("j_ko_b", "iv_ko_c", new(0.34f, 0.939f, -0.056f)),
            ("j_oya_a", "j_oya_b", new(0.76f, 0.326f, -0.563f)),
        }, new(0.436f, -0.516f, -0.737f));

    // the balls: cupped from below - the palm up under the ball, the fingers round its front-bottom (someone else's:
    // your fingers pointing back between their legs, you're in front of them)
    private static readonly PartGrip BallsGrip = new(0.4533f,
        new(0.0f, -0.045f, 0.015f), new(0f, 0.97f, -0.24f), new(0f, 0.1f, 0.99f),
        new(0f, 0.15f, -0.99f),
        new (string, string, Vector3)[] {
            ("j_hito_a", "j_hito_b", new(0.93f, 0.36f, 0.05f)), ("j_hito_b", "iv_hito_c", new(0.6f, 0.8f, 0.02f)),
            ("j_naka_a", "j_naka_b", new(0.94f, 0.34f, 0.02f)), ("j_naka_b", "iv_naka_c", new(0.58f, 0.81f, 0.0f)),
            ("j_kusu_a", "j_kusu_b", new(0.94f, 0.33f, -0.03f)), ("j_kusu_b", "iv_kusu_c", new(0.6f, 0.8f, -0.03f)),
            ("j_ko_a", "j_ko_b", new(0.93f, 0.35f, -0.08f)), ("j_ko_b", "iv_ko_c", new(0.62f, 0.78f, -0.05f)),
            ("j_oya_a", "j_oya_b", new(0.76f, 0.33f, -0.56f)),
        }, new(0.3f, -0.9f, -0.3f));

    private static readonly PartGrip ButtGrip = new(0.4533f,
        new(0.108f, -0.232f, -0.075f), new(-0.141f, 0.989f, -0.036f), new(-0.254f, -0.001f, 0.967f),
        new(0f, -1f, 0f),   // someone else's: your fingers point down their cheek
        new (string, string, Vector3)[] {
            ("j_hito_a", "j_hito_b", new(0.985f, 0.149f, -0.092f)), ("j_hito_b", "iv_hito_c", new(0.864f, 0.496f, -0.084f)),
            ("j_naka_a", "j_naka_b", new(0.993f, 0.119f, 0.029f)), ("j_naka_b", "iv_naka_c", new(0.73f, 0.683f, 0.027f)),
            ("j_kusu_a", "j_kusu_b", new(0.992f, 0.087f, 0.093f)), ("j_kusu_b", "iv_kusu_c", new(0.754f, 0.653f, 0.079f)),
            ("j_ko_a", "j_ko_b", new(0.988f, 0.128f, 0.092f)), ("j_ko_b", "iv_ko_c", new(0.79f, 0.608f, 0.082f)),
            ("j_oya_a", "j_oya_b", new(0.759f, 0.339f, -0.556f)),
        }, new(0.307f, -0.896f, -0.318f));

    // tuned in game on top of the example poses (side, up, forward cm; turn, tilt, roll; finger, thumb curl; elbow)
    private static readonly float[] ButtBase = { -2.5f, 8.5f, -5.3f, 16.2f, 90f, 20.3f, 0f, 0f, -90f };
    private static readonly float[] BreastBase = new float[Settings.TuneLength];
    internal static float[] BaseTune(ZoneKind kind) => kind == ZoneKind.Butt ? ButtBase : BreastBase;

    private const float PartFollow = 0.8f;

    internal static PartGrip? PartGripFor(ZoneKind kind) => kind switch {
        ZoneKind.Breasts => BreastGrip, ZoneKind.Butt => ButtGrip, ZoneKind.Balls => BallsGrip, _ => null,
    };

    /// <summary>Hands only grab these (the rest: the normal grab).</summary>
    /// <summary>The penis grip made for the arm: as you've set it - always for a stroking hand (a hand DPS), so it's
    /// the same on every screen whatever each one's own setting.</summary>
    private bool AdaptiveGrip(HandHold hold) => config.PenisAdaptiveGrip || hold.Stroking;

    /// <summary>A part's bone and its body's frame (world): left, up, forward, and the width the grip is measured in.</summary>
    private bool PartFrame(nint actor, ZoneDef def, out Vector3 anchor, out Vector3 left, out Vector3 up, out Vector3 forward, out float width) {
        anchor = left = up = forward = default; width = 0;
        if(!Root(actor, out var at, out var turn, out var scale)) return false;
        var body = BodyFor(actor);
        Vector3 World(Vector3 model) => at + Vector3.Transform(model * scale, turn);
        var breasts = def.Kind == ZoneKind.Breasts;
        if(!ModelPoint(actor, body, def.Bone, out var bone) ||
            !ModelPoint(actor, body, breasts ? "j_ude_a_l" : "j_asi_a_l", out var l) || !ModelPoint(actor, body, breasts ? "j_ude_a_r" : "j_asi_a_r", out var r) ||
            !ModelPoint(actor, body, breasts ? "j_sebo_c" : "j_kosi", out var low) || !ModelPoint(actor, body, breasts ? "j_kubi" : "j_sebo_a", out var high) ||
            !ModelPoint(actor, body, "j_kosi", out var pelvis) || !ModelPoint(actor, body, "j_kubi", out var neck)) return false;
        anchor = World(bone);
        width = Vector3.Distance(World(pelvis), World(neck));   // the spine: the size the grip is measured in
        var across = World(l) - World(r);
        if(width < 1e-4f || across.LengthSquared() < 1e-8f) return false;
        left = Vector3.Normalize(across);
        var rise = World(high) - World(low);
        up = SafeNormal(rise - left * Vector3.Dot(rise, left), Vector3.UnitY);
        forward = Vector3.Cross(left, up);
        return true;
    }

    /// <summary>
    /// The fingers must lie across the palm: where the way they're meant to point is nearly the way the palm faces (the very
    /// top of a breast - the palm facing down onto it, the example's fingers pointing down too) which way is "forward" is a
    /// coin toss and the hand flips over. There they go the way your arm reaches (from <paramref name="shoulder"/> to the
    /// palm's spot) instead - eased between the two, so nothing jumps.
    /// </summary>
    internal static Vector3 FingersAcrossPalm(Vector3 fingerWay, Vector3 palmFace, Vector3 palmTarget, Vector3 shoulder) {
        var flat = fingerWay - palmFace * Vector3.Dot(fingerWay, palmFace);
        var sure = Math.Clamp(flat.Length() / 0.5f, 0, 1);   // (more than 30 degrees off the palm's facing: as meant)
        if(sure >= 1) return fingerWay;
        var armWay = palmTarget - shoulder;
        armWay -= palmFace * Vector3.Dot(armWay, palmFace);
        if(armWay.LengthSquared() <= 1e-8f) return fingerWay;
        armWay = Vector3.Normalize(armWay);
        var meant = flat.LengthSquared() > 1e-8f ? Vector3.Normalize(flat) : armWay;
        // turned from the arm's way toward the meant one, round the palm's facing - as far as it's sure of it
        var palmAxis = Vector3.Normalize(palmFace);
        var apart = MathF.Atan2(Vector3.Dot(Vector3.Cross(armWay, meant), palmAxis), Vector3.Dot(armWay, meant));
        return SafeNormal(Vector3.Transform(armWay, Quaternion.CreateFromAxisAngle(palmAxis, apart * sure)), fingerWay);
    }

    /// <summary>Where the palm goes, which way it faces and the fingers point.</summary>
    private unsafe void AimPalm(HandSolve solve) {
        var set = solve.Set;
        var (actor, rootAt, rootTurn, rootScale) = (set.Actor, set.RootAt, set.RootTurn, set.RootScale);
        var (hold, side) = (solve.Hold, solve.Side);
        // where the palm should go (own model space): just off the surface, facing it
        solve.Surface = Vector3.Transform(hold.Part.SurfaceWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        solve.Outward = SafeNormal(Vector3.Transform(hold.Part.OutwardWorld, Quaternion.Inverse(rootTurn)), -Vector3.UnitZ);
        solve.HandDistance = hold.Arm.Distance(config);
        solve.PalmTarget = solve.Surface + solve.Outward * (0.03f + solve.HandDistance);
        // where the fingers point: round the part from its body's "up", by the part's finger angle (flat to the surface);
        // mirrored on the right-hand parts, so 90 always means toward the body's middle
        var def = solve.Def = ZoneDef.All[hold.Zone];
        solve.PartUp = SafeNormal(Vector3.Transform(hold.Part.UpWorld, Quaternion.Inverse(rootTurn)), set.BodyUp);
        var along = SafeNormal(solve.PartUp - solve.Outward * Vector3.Dot(solve.PartUp, solve.Outward), SafeNormal(Vector3.Cross(solve.Outward, Vector3.UnitX), Vector3.UnitY));
        var across = Vector3.Cross(solve.Outward, along);
        var angle = (def.FingerAngle + config.PalmTurn) * MathF.PI / 180;
        if(def.Bone.EndsWith("_r", StringComparison.Ordinal)) angle = -angle;
        solve.FingerWay = SafeNormal(along * MathF.Cos(angle) + across * MathF.Sin(angle), along);
        solve.PalmFace = -solve.Outward;
        // the penis: the grip from the animation - round the shaft, palm toward it, fingers wrapped
        solve.Grip = def.Kind == ZoneKind.Penis && hold.Grip.HasChain && !hold.Slap && !hold.Finger && !hold.Pat;   // (a slap: an open palm against it, not the grip; fingering: below)
        solve.StrokeChain = -1;
        solve.StrokeT = hold.Grip.GripT;
        solve.StrokePoint = solve.StrokeDir = default;
        solve.ShaftArmGrip = false;
        if(solve.Grip) AimAtShaft(solve);
        AimAtLoosePart(solve);
        AimToFinger(solve);
        AimAtPart(solve);
        // onto the real mesh, followed exactly this frame: the palm on it (its own skin's depth off it), flat to it;
        // the fingers then curl until they touch it. Nothing eased or nudged - it's where the mesh is.
        solve.OnSkin = false;
        solve.LandedAt = null;   // (the spot on the skin without the glide to it: the rebuilt arm goes over by itself)
        solve.Carried = false;
        solve.Unit = 1 / MathF.Max(rootScale.Y, 0.01f);
        solve.Wheel = (def.Kind == ZoneKind.Butt ? 0 : solve.HandDistance) * solve.Unit;   // the butt's wheel slides the spot instead
        solve.MeasuredDepth = old.PalmDepth(actor, side);
        solve.PalmDepth = (solve.MeasuredDepth > 0 ? solve.MeasuredDepth : PalmThickness) * solve.HandGrow;
        solve.Touch = def.Kind == ZoneKind.Skin;   // resting on the skin anywhere: flat on it, nothing pulled
        hold.Spot.OwnBody = hold.Actor == actor;
        AimAtHand(solve);
        if(config.SnapToSkin && (solve.Grip || solve.PartGrip != null || solve.Touch) && Skin(hold.Actor) is { } skinCloud &&
            Root(hold.Actor, out solve.HeldAt, out solve.HeldTurn, out solve.HeldScale)) {
            solve.ToMineTurn = Quaternion.Inverse(rootTurn);
            if(solve.Grip) AimRoundShaft(solve, skinCloud);
            else AimOnSkin(solve, skinCloud);
        }
        if(!solve.OnSkin) solve.PalmTarget += solve.FallbackShift;
    }

    /// <summary>A penis: the grip from the animation, round the shaft.</summary>
    private unsafe void AimAtShaft(HandSolve solve) {
        var set = solve.Set;
        var (body, dt, rootAt, rootTurn, rootScale) = (set.Body, set.Dt, set.RootAt, set.RootTurn, set.RootScale);
        var pose = set.Pose;
        var (hold, side) = (solve.Hold, solve.Side);
        // (a stroking hand: the shaft as posed this very frame)
        if(hold.Stroking && StrokeShaftNow(hold.Actor, hold.Grip.ChainIndex, solve.StrokeT, out solve.StrokePoint, out solve.StrokeDir, out solve.StrokeChain))
            SmoothStroke(hold, solve.StrokePoint, solve.StrokeDir, dt);
        // the shaft where the hand is (it follows the hand: see the chain posing)
        var gripPoint = Vector3.Transform(hold.Grip.GripPointWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        var z = SafeNormal(Vector3.Transform(hold.Grip.ShaftDirWorld, Quaternion.Inverse(rootTurn)), Vector3.UnitZ);
        ShaftFrame(hold, rootTurn, z, out var x, out var y);
        if(hold.Stroking && hold.Grip.StrokeNudge != Vector2.Zero) gripPoint += (x * hold.Grip.StrokeNudge.X + y * hold.Grip.StrokeNudge.Y) * MathF.Max(hold.Grip.ShaftScale, 0.3f) / MathF.Max(rootScale.Y, 0.01f);
        var mirror = side == 0 ? -1f : 1f;
        var scaleBy = hold.Part.Size / GripSize;
        solve.PalmFace = SafeNormal(x * GripPalm.X * mirror + y * GripPalm.Y + z * GripPalm.Z, solve.PalmFace);
        solve.FingerWay = SafeNormal(x * GripFingers.X * mirror + y * GripFingers.Y + z * GripFingers.Z, solve.FingerWay);
        // the tube: the shaft's thickness (the wheel sets it), grown with its bones' scale; the palm sits on it
        // measured from the character's model when that's done (times how snug), else the thickness setting
        var measured = MeasuredRadius(hold.Actor);
        var tube = new Tube(gripPoint, z, (measured > 0 ? measured * config.PenisFit : config.PenisRadius) * hold.Grip.ShaftScale * shafts.SoftAcrossNow(hold.Actor) / MathF.Max(rootScale.Y, 0.01f));
        // (its whole body measured: as thick as its skin is right where the hand holds it, from its rings as posed -
        // a tapered or flared one too, and the fingers further along it as thick as it is there)
        if(MeasuredShaftAt(hold.Actor, hold.Grip.GripPointWorld, out var ringRadius, out var ringSlope, out var ringLeast, out var ringMost, glance)) {
            var fitIn = config.PenisFit / MathF.Max(rootScale.Y, 0.01f);
            tube = tube with { Radius = ringRadius * fitIn, Slope = ringSlope * config.PenisFit, Below = MathF.Max(0f, ringRadius - ringLeast) * fitIn, Above = MathF.Max(0f, ringMost - ringRadius) * fitIn };
        }
        if(testToy.ShaftOf(hold.Actor) is { } toyTube) tube = tube with { Radius = toyTube.Radius / MathF.Max(rootScale.Y, 0.01f), Slope = 0f };   // (the test toy: its own thickness)
        if(hold.Stroking && hold.Grip.StrokeThick != 0) tube = tube with { Radius = MathF.Max(0.004f, tube.Radius + hold.Grip.StrokeThick / MathF.Max(rootScale.Y, 0.01f)) };
        solve.Tube = tube;
        solve.FingerThick = 0.008f * scaleBy * solve.HandGrow;
        solve.DirectedGrip = ChooseGripTurn && hold.Stroking && hold.Grip.GripFrom is 1 or 2 && ChooseGrip(set);
        if(solve.DirectedGrip) {
            solve.Surface = gripPoint;
            return;
        }
        // the palm sits on the same side of the shaft as in the animation (that side, off the surface by a palm's
        // thickness) - so a thicker shaft only moves it straight out, it never slides round
        var radial = SafeNormal(x * GripOffset.X * mirror + y * GripOffset.Y, -x * mirror);
        // (made for where your arm comes from - in front, behind, the side, above, your own: see ShaftGripFromArm)
        var armGrip = ShaftGripFromArm(hold, side, gripPoint, z, x, y, solve.Shoulder, out var armRadial, out var armPalm, out var armFingers);
        solve.ShaftArmGrip = armGrip;
        if(armGrip) {
            radial = armRadial;
            solve.FingerWay = armFingers;
        }
        solve.PalmTarget = gripPoint + radial * (tube.Radius + 0.01f * scaleBy + config.PenisHandDistance / MathF.Max(rootScale.Y, 0.01f));
        // (the shaft across the fingers' base, not the palm's middle: there the fingers reach right round it)
        if(armGrip) solve.PalmTarget -= solve.FingerWay * GripAlongPalm(body, pose, side, 2f * tube.Radius);
        // the palm faces the shaft's middle (flat against it), the fingers carry on round it
        solve.PalmFace = -radial;
        solve.Surface = gripPoint;
    }

    /// <summary>An ear, a tail, a lock of hair: held like a rope. Sets LooseGrip if it's one of them.</summary>
    private unsafe void AimAtLoosePart(HandSolve solve) {
        var set = solve.Set;
        var (actor, rootAt, rootTurn, rootScale) = (set.Actor, set.RootAt, set.RootTurn, set.RootScale);
        var pose = set.Pose;
        var (hold, side, upper, def) = (solve.Hold, solve.Side, solve.Upper, solve.Def);
        // an ear / the tail / a lock of hair (as thick as an ear): held like a rope - the palm on it from your side, the
        // fingers wrapped round it
        solve.LooseGrip = !solve.Grip && def.Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair && hold.Loose;
        if(solve.LooseGrip && Read(pose, upper, out var looseShoulder, out _)) {
            var gripPoint = Vector3.Transform(hold.Grip.GripPointWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            var z = SafeNormal(Vector3.Transform(hold.Grip.ShaftDirWorld, Quaternion.Inverse(rootTurn)), Vector3.UnitY);
            var toMe = looseShoulder - gripPoint;
            var radial = SafeNormal(toMe - z * Vector3.Dot(toMe, z), SafeNormal(Vector3.Cross(z, Vector3.UnitX), Vector3.UnitZ));
            // the fingers go round it, one way or the other: down if they can (an overhand grip), else toward your middle
            var wrapWay = SafeNormal(Vector3.Cross(z, radial), Vector3.UnitY);
            if(hold.Wrap.LooseFingers == 0) {
                var downness = Vector3.Dot(wrapWay, -set.BodyUp);
                hold.Wrap.LooseFingers = downness < -0.2f || (MathF.Abs(downness) <= 0.2f && Vector3.Dot(old.OffBody(wrapWay), side == 0 ? -Vector3.UnitX : Vector3.UnitX) < 0) ? -1 : 1;
            }
            wrapWay *= hold.Wrap.LooseFingers;
            var looseUnit = 1 / MathF.Max(rootScale.Y, 0.01f);
            var looseRadius = (def.Kind == ZoneKind.Tail ? config.TailRadius : config.EarRadius) * hold.Part.Size * looseUnit;
            // (the tail: as thick as its skin is there - the wheel's setting then a change to that: TailFit.cs)
            if(def.Kind == ZoneKind.Tail && !float.IsNaN(hold.Wrap.TailFitRadius))
                looseRadius = MathF.Max(0.004f, hold.Wrap.TailFitRadius + (config.TailRadius - TailRadiusUsual) * hold.Part.Size) * looseUnit;
            var looseDepth = (old.PalmDepth(actor, side) is var pd && pd > 0 ? pd : PalmThickness) * solve.HandGrow;
            solve.Tube = new Tube(gripPoint, z, looseRadius);
            solve.FingerThick = FingerThickness * solve.HandGrow;
            solve.PalmTarget = gripPoint + radial * (looseRadius + looseDepth);
            solve.PalmFace = -radial;
            solve.FingerWay = wrapWay;
            solve.Surface = gripPoint + radial * looseRadius;
        } else solve.LooseGrip = false;
    }

    /// <summary>Fingering: the middle finger from rubbing to inside, through the stroke. Sets Fingering if it's that.</summary>
    private unsafe void AimToFinger(HandSolve solve) {
        var set = solve.Set;
        var (body, rootAt, rootTurn, rootScale) = (set.Body, set.RootAt, set.RootTurn, set.RootScale);
        var pose = set.Pose;
        var (hold, side) = (solve.Hold, solve.Side);
        // fingering her (a hand DPS on a pussy - HandDps.cs): down over her mound, the palm to her, the fingers along her
        // slit (rubbing her) - blended, through the stroke, to the middle finger in her; placed in her hips' own frame
        // (j_kosi) as the user posed it. The arm reaches for the middle knuckle, the fingers aimed (FingeringHand)
        solve.Fingering = false;
        solve.FingerTipWanted = default;   // (as drawn - not undone for Customize+ as the rest is below)
        solve.FingerMiddleAt = solve.FingerLastAt = solve.FingerTipAt = solve.FingerIndexBeside = default;
        solve.FingerDepth = solve.FingerGraspDepth = solve.FingerGraspDeepest = 0;   // (...the grasp's: m past her entrance, her size, and the stroke's deepest - HandGrasp.cs)
        solve.HerPose = hold.Finger ? Pose(hold.Actor, out _) : null;
        if(hold.Finger && !hold.Slap && !solve.Grip && hold.Grip.FingerHole != null && solve.HerPose != null && solve.HerPose->Skeleton != null &&
           Root(hold.Actor, out var herAt, out var herTurn, out var herScale) && Read(solve.HerPose, BoneIndex(HandBody(hold.Actor), solve.HerPose, "j_kosi"), out var kosiAt, out var kosiTurn)) {
            solve.Fingering = true;
            var toMine = Quaternion.Inverse(rootTurn);
            var unitF = 1 / MathF.Max(rootScale.Y, 0.01f);
            // her race's size against the body the pose was taken on
            var herCount = Math.Min(Math.Min(solve.HerPose->Skeleton->Bones.Length, solve.HerPose->ModelPose.Length), Math.Min(solve.HerPose->LocalPose.Length, solve.HerPose->Skeleton->ReferencePose.Length));
            var herUnit = KissUnit(HandBody(hold.Actor), solve.HerPose, herCount);
            var raceScale = herUnit > 0 && FingerShapeUnit > 0 ? herUnit / FingerShapeUnit : 1f;
            // (her body measured: the shapes - posed round the pussy's spot as it comes - moved to where her opening
            // really is, and the fingers beside each other as far apart as it's wide - MeasuredSpots.cs)
            var openingShift = MeasuredSpots.OpeningShift(hold.Actor, raceScale);
            // (...measured against her hips as they're drawn: on them as they'll be drawn - Customize+ can have them moved by a
            // cm. From behind only with her pussy's spot left as it comes: the hand's turned about that one, which holeSpots.World
            // has on them then too)
            if(openingShift != Vector3.Zero && (hold.Grip.FingerWhich != 1 || MeasuredSpots.LeftAlone(holeSpots.For(hold.Actor, 0), 0)) && MeasuredHip(hold.Actor, out var hipAt, out var hipTurn))
                (kosiAt, kosiTurn) = (hipAt, hipTurn);
            var openingHalf = openingShift != Vector3.Zero ? measuredSpots.OpeningHalf(hold.Actor, 0) : float.NaN;
            var spread = float.IsFinite(openingHalf) ? Math.Clamp(openingHalf / (FingerShapeHalf * raceScale), 0.7f, 1.5f) : 1f;
            // her kosi frame, in your model space (cm, hers): the shapes are a left hand's, the right one mirrored (z)
            var mirrorZ = side == 0 ? 1f : -1f;
            Vector3 KosiTurned(Vector3 v) => Vector3.Transform(Vector3.Transform(Vector3.Transform(v, kosiTurn), herTurn), toMine);
            Vector3 KosiAt(Vector3 cm) {
                var hers = kosiAt + Vector3.Transform(new Vector3(cm.X, cm.Y, cm.Z * mirrorZ) * (raceScale / 100f) + openingShift, kosiTurn);
                return Vector3.Transform(herAt + Vector3.Transform(hers * herScale, herTurn) - rootAt, toMine) / rootScale;
            }
            // (the butthole: the same hand, turned round her (half a turn about her spine) and moved from her pussy to it -
            // from behind)
            var analTurn = Quaternion.Identity;
            var analTilt = Quaternion.Identity;
            Vector3 analPivot = Vector3.Zero, analShift = Vector3.Zero, analTip = Vector3.Zero;
            if(hold.Grip.FingerWhich == 1 && holeSpots.World(hold.Actor, 0, holeSpots.For(hold.Actor, 0), out var frontWorld, out _) && holeSpots.World(hold.Actor, 1, hold.Grip.FingerHole, out var backWorld, out _)) {
                Vector3 Mine(Vector3 world) => Vector3.Transform(world - rootAt, toMine) / rootScale;
                var spine = Read(solve.HerPose, BoneIndex(HandBody(hold.Actor), solve.HerPose, "j_sebo_c"), out var herChest, out _) ? herChest - kosiAt : Vector3.UnitY;
                var upMine = SafeNormal(Vector3.Transform(Vector3.Transform(spine, herTurn), toMine), Vector3.UnitY);
                analTurn = Quaternion.CreateFromAxisAngle(upMine, MathF.PI);
                analPivot = Mine(frontWorld);
                analShift = Mine(backWorld) - analPivot;
                // (and toward the side its arm comes from - round her front-to-back line, about the fingertip: the wrist
                // in line with the forearm, not bent hard across)
                if(Read(solve.HerPose, BoneIndex(HandBody(hold.Actor), solve.HerPose, "j_asi_a_l"), out var herHipLeft, out _) && Read(solve.HerPose, BoneIndex(HandBody(hold.Actor), solve.HerPose, "j_asi_a_r"), out var herHipRight, out _)) {
                    var leftMine = SafeNormal(Vector3.Transform(Vector3.Transform(herHipLeft - herHipRight, herTurn), toMine), Vector3.UnitX);
                    var frontMine = SafeNormal(Vector3.Cross(leftMine, upMine), Vector3.UnitZ);
                    var aside = Vector3.Dot(solve.Shoulder - Mine(backWorld), leftMine);
                    analTilt = Quaternion.CreateFromAxisAngle(frontMine, -FingerBehindTilt * Math.Clamp(aside / 0.08f, -1f, 1f));
                }
            }
            Vector3 AnalTurned(Vector3 at) => analPivot + analShift + Vector3.Transform(at - analPivot, analTurn);
            Vector3 Anal(Vector3 at) => hold.Grip.FingerWhich == 1 ? analTip + Vector3.Transform(AnalTurned(at) - analTip, analTilt) : at;
            Vector3 KosiWay(Vector3 v) => Vector3.Transform(Vector3.Transform(SafeNormal(KosiTurned(new Vector3(v.X, v.Y, v.Z * mirrorZ)), Vector3.UnitY), analTurn), analTilt);
            // (moved by the fingering's own left, up and forward (metres, her height's): her left, up her, her front)
            var moved = hold.Stroking ? KosiTurned(new Vector3(-hold.Grip.FingerHigh, -hold.Grip.StrokeNudge.Y, hold.Grip.StrokeNudge.X)) * (herScale.Y * unitF) : Vector3.Zero;
            // through the stroke: rubbing her (out) to in her (in) - as far in as the amount takes it
            var shapeT = Math.Clamp(hold.Grip.GripT, 0f, 1f) * Math.Clamp(hold.Grip.StrokeAmount, 0.1f, 1f);
            var rub = FingerRubbing;
            var inside = FingerInside;
            if(hold.Grip.FingerWhich == 1) analTip = AnalTurned(KosiAt(Vector3.Lerp(rub.Tip, inside.Tip, shapeT)) + moved);
            var knuckleAt = Anal(KosiAt(Vector3.Lerp(rub.Knuckle, inside.Knuckle, shapeT)) + moved);
            var middleAt = Anal(KosiAt(Vector3.Lerp(rub.Middle, inside.Middle, shapeT)) + moved);
            var lastAt = Anal(KosiAt(Vector3.Lerp(rub.Last, inside.Last, shapeT)) + moved);
            var tipAt = Anal(KosiAt(Vector3.Lerp(rub.Tip, inside.Tip, shapeT)) + moved);
            // (the joints and tip off the knuckle as far as your own middle finger's long against the pose's (as drawn:
            // knuckle to middle joint, to the last, and on to its tip - FingerTip): a longer, shorter hand's tip lands too)
            float myLength = 0;
            if(Read(pose, BoneIndex(body, pose, Sided.Bone("j_naka_a_", SideName[side])), out var myKnuckle, out _) && Read(pose, BoneIndex(body, pose, Sided.Bone("j_naka_b_", SideName[side])), out var myMiddle, out _)) {
                var myFirst = Vector3.Distance(myKnuckle, myMiddle);
                myLength = (Read(pose, BoneIndex(body, pose, Sided.Bone("iv_naka_c_", SideName[side])), out var myLast, out _) ? myFirst + Vector3.Distance(myMiddle, myLast) * 1.8f : myFirst * 2.1f) * solve.HandGrow;
            }
            var poseLength = Vector3.Distance(knuckleAt, middleAt) + Vector3.Distance(middleAt, lastAt) + Vector3.Distance(lastAt, tipAt);
            var fingerScale = poseLength > 1e-5f && myLength > 1e-5f ? Math.Clamp(myLength / poseLength, 0.5f, 2f) : 1f;
            solve.PalmTarget = knuckleAt;
            solve.FingerMiddleAt = knuckleAt + (middleAt - knuckleAt) * fingerScale;
            solve.FingerLastAt = knuckleAt + (lastAt - knuckleAt) * fingerScale;
            solve.FingerTipAt = knuckleAt + (tipAt - knuckleAt) * fingerScale;
            solve.FingerIndexBeside = Vector3.Transform(Vector3.Transform(KosiTurned(new Vector3(FingerIndexBeside.X, FingerIndexBeside.Y, FingerIndexBeside.Z * mirrorZ)) * (raceScale * spread / 100f * herScale.Y * unitF), analTurn), analTilt);
            solve.FingerTipWanted = solve.FingerTipAt;
            // (the hand's line and the palm's way, the palm squared to it)
            solve.FingerWay = KosiWay(Vector3.Lerp(rub.Forward, inside.Forward, shapeT));
            var palmWay = KosiWay(Vector3.Lerp(rub.Palm, inside.Palm, shapeT));
            solve.PalmFace = SafeNormal(palmWay - solve.FingerWay * Vector3.Dot(palmWay, solve.FingerWay), palmWay);
            // (how deep, once in: half a centimetre rubbing her, one and a half in her)
            solve.FingerDepth = (0.005f + 0.01f * shapeT) * raceScale;
            solve.FingerGraspDepth = (GraspRubDepth + (GraspInDepth - GraspRubDepth) * shapeT) * raceScale * herScale.Y;
            solve.FingerGraspDeepest = GraspInDepth * raceScale * herScale.Y;
            // (and what the body bends forward to reach, if it has to: the further of the two knuckles - the same all
            // through the stroke, so the arm does the in and out, not the body - FingerReachBend)
            var reachRub = Anal(KosiAt(rub.Knuckle) + moved);
            var reachInside = Anal(KosiAt(inside.Knuckle) + moved);
            hold.Grip.FingerReachWorld = set.ToWorld(Vector3.Distance(solve.Shoulder, reachRub) >= Vector3.Distance(solve.Shoulder, reachInside) ? reachRub : reachInside);
            hold.Grip.FingerReachFrame = renderFrame;
            solve.Surface = solve.FingerTipAt;
            // her pussy opened a little round them (HoleOpen.cs) - by the one hand in her, never as well as a DPS into it
            // (nor the test toy in your own: DpsProp.cs opens it then) - and only once they're really in her, as deep as
            // they are (last frame's: measured once posed, below)
            if(FingersIn(hold) && holds.FingerHandOn(hold.Actor, hold.Grip.FingerWhich) == hold && !scene.Dps.Takes(hold.Actor, hold.Grip.FingerWhich) && !(testToy.Working == 0 && hold.Actor == (SelfActor()?.Address ?? 0)))
                openHoles.Note(hold.Actor, hold.Grip.FingerWhich, MathF.Max(hold.Grip.FingerDepth, 0f), FingerOpen * SmoothStep(hold.Weight), 1f);
        }
    }

    /// <summary>Breasts and butt: as in the example poses. Leaves PartGrip null if it's neither.</summary>
    private unsafe void AimAtPart(HandSolve solve) {
        var set = solve.Set;
        var (actor, rootAt, rootTurn, rootScale) = (set.Actor, set.RootAt, set.RootTurn, set.RootScale);
        var (hold, side, def) = (solve.Hold, solve.Side, solve.Def);
        // breasts / butt: the hand as in the example poses
        solve.PartGrip = solve.Grip || solve.LooseGrip ? null : PartGripFor(def.Kind);
        solve.FallbackShift = Vector3.Zero;
        solve.PartForward = Vector3.UnitZ;   // the grabbed body's forward (your model space)
        solve.ElbowWay = null;
        solve.Tune = null;
        solve.MirrorSide = def.Bone.EndsWith("_r", StringComparison.Ordinal) ? -1f : 1f;
        // your hand on your own other side (left hand on the right breast / cheek): the example grip is the other
        // hand's - mirrored over it'd be the wrong way round (the palm turned out, the wrist twisted). Its own shape,
        // flat on the skin, the fingers round the part as in the example poses (TouchPresets: SelfCross...)
        solve.CrossingPart = hold.Actor == actor && def.Kind is ZoneKind.Breasts or ZoneKind.Butt &&
            (def.Bone.EndsWith("_r", StringComparison.Ordinal) ? side == 0 : def.Bone.EndsWith("_l", StringComparison.Ordinal) && side == 1);
        if(solve.PartGrip != null && PartFrame(hold.Actor, def, out var anchorWorld, out var leftWorld, out var upWorld, out var forwardWorld, out var widthWorld)) {
            var toModel = Quaternion.Inverse(rootTurn);
            Vector3 lm = Vector3.Transform(leftWorld, toModel), um = Vector3.Transform(upWorld, toModel), fm = Vector3.Transform(forwardWorld, toModel);
            var mirrorPart = def.Bone.EndsWith("_r", StringComparison.Ordinal) ? -1f : 1f;
            Vector3 InBody(Vector3 v) => lm * v.X * mirrorPart + um * v.Y + fm * v.Z;
            var anchor = Vector3.Transform(anchorWorld - rootAt, toModel) / rootScale;
            // the tuned defaults (from testing) plus the sliders on top
            var saved = config.TuneFor(def.Kind);
            var baseTune = BaseTune(def.Kind);
            solve.Tune = new float[saved.Length];
            // (the tuning is for grabbing yourself - someone else's part: the grip from their body, untuned)
            if(hold.Actor == actor && !solve.CrossingPart)
                for(var i = 0; i < solve.Tune.Length; i++) solve.Tune[i] = saved[i] + (i < baseTune.Length ? baseTune[i] : 0);
            // tuning: cm on a usual body (spine about 0.35 m)
            var offset = solve.PartGrip.Offset + new Vector3(solve.Tune[0], solve.Tune[1], solve.Tune[2]) / 100f / 0.35f * solve.PartGrip.Width / 0.4533f;
            var k = widthWorld / solve.PartGrip.Width / MathF.Max(rootScale.Y, 0.01f);
            solve.PalmFace = SafeNormal(InBody(solve.PartGrip.Palm), solve.PalmFace);
            solve.FingerWay = SafeNormal(InBody(hold.Actor == actor ? solve.PartGrip.Fingers : solve.PartGrip.OthersFingers), solve.FingerWay);
            if(solve.CrossingPart && TouchPresets.PartShapeFor(def.Kind, false, 0, true) is { } crossShape) {
                // (the palm on the part's middle, facing it - flattened onto the skin below; the fingers as posed)
                solve.PalmFace = SafeNormal(InBody(solve.PartGrip.Palm * new Vector3(-1, 1, 1)), solve.PalmFace);   // (from its inner side, not the outer)
                solve.FingerWay = SafeNormal(InBody(crossShape.Dir), solve.FingerWay);
            }
            // the wheel / hand distance setting: closer or further than the example (3 cm = as in it)
            // the wheel / hand distance: the butt moves forward / back (+ = back, away from it), the breasts off the palm
            var away = def.Kind == ZoneKind.Butt ? -fm : -solve.PalmFace;
            var palmFromBone = InBody(offset) * k;
            solve.FallbackShift = away * solve.HandDistance / MathF.Max(rootScale.Y, 0.01f);   // (the wheel, off the skin)
            solve.PartForward = fm;
            // the part pulled / jiggling: the hand moves the way the part's own bone does (its slide is already in the
            // bone's spot; its turn and swell carried here) - a bit less than the bone, as the skin only partly follows it
            if(bodies.TryGetValue(hold.Actor, out var partBody) && partBody.Springs[hold.Zone] is { } partSpring &&
                Root(hold.Actor, out _, out var partTurn, out _)) {
                var turnInMine = Quaternion.Normalize(toModel * partTurn * partSpring.Rotation * Quaternion.Inverse(partTurn) * rootTurn);
                palmFromBone = Vector3.Transform(palmFromBone, Quaternion.Slerp(Quaternion.Identity, turnInMine, PartFollow)) *
                    (1 + partSpring.Bulge * PartFollow);
            }
            solve.PalmTarget = anchor + palmFromBone;
            solve.Surface = anchor;
            if(hold.Actor == actor && !solve.CrossingPart) solve.ElbowWay = InBody(solve.PartGrip.Elbow);   // (across: the examples' elbow - ArmPoses.cs)
            // tuning: turn (round the palm's facing), tilt (fingers toward / away from it), roll (round the fingers) -
            // mirrored on the right-hand parts so both sides tune alike
            var sideAxis = SafeNormal(Vector3.Cross(solve.PalmFace, solve.FingerWay), Vector3.UnitX);
            const float rad = MathF.PI / 180;
            var adjust = Quaternion.CreateFromAxisAngle(solve.PalmFace, solve.Tune[3] * rad * solve.MirrorSide) *
                Quaternion.CreateFromAxisAngle(sideAxis, solve.Tune[4] * rad) *
                Quaternion.CreateFromAxisAngle(SafeNormal(solve.FingerWay, Vector3.UnitY), solve.Tune[5] * rad * solve.MirrorSide);
            solve.PalmFace = Vector3.Normalize(Vector3.Transform(solve.PalmFace, adjust));
            solve.FingerWay = Vector3.Normalize(Vector3.Transform(solve.FingerWay, adjust));
        } else solve.PartGrip = null;
    }

    /// <summary>Hand in hand, between the two. Sets Met if they meet.</summary>
    private unsafe void AimAtHand(HandSolve solve) {
        var set = solve.Set;
        var (actor, rootAt, rootTurn, rootScale) = (set.Actor, set.RootAt, set.RootTurn, set.RootScale);
        var (hold, side, def) = (solve.Hold, solve.Side, solve.Def);
        // holding hands: both hands meet between you, as in the example (their arm comes too - see the partners)
        // (holding both hands: face to face - each pair of hands between you on its side)
        // (which way of holding them: /slappy cpose - HoldPoses.cs)
        var meetFacing = def.Kind == ZoneKind.Hand && holds.FacingPair(actor, hold.Actor);
        var meetKind = def.Kind == ZoneKind.Hand ? holdPoses.KindFor(actor, hold.Actor, meetFacing) : -1;
        (string Joint, Quaternion K)[]? meetShape = null;
        Vector3? meetElbow = null;
        Vector3 meetPalm = default, meetFace = default, meetFingers = default;
        solve.Met = false;
        var meetLead = false;
        if(def.Kind == ZoneKind.Hand) {
            if(meetKind >= 0) solve.Met = holdPoses.Meet(meetKind, actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone), set.Pose.Stance, out meetPalm, out meetFace, out meetFingers, out meetLead, out meetShape, out meetElbow);
            if(!solve.Met) {
                meetShape = null;
                meetElbow = null;
                solve.Met = meetFacing
                    ? HandInHand.FaceMeet(actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone), set.Pose.Stance, out meetPalm, out meetFace, out meetFingers, out meetLead)
                    : HandInHand.HandMeet(actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone), out meetPalm, out meetFace, out meetFingers, out meetLead);
            }
        }
        if(solve.Met) {
            var toMineMeet = Quaternion.Inverse(rootTurn);
            solve.PalmTarget = Vector3.Transform(meetPalm - rootAt, toMineMeet) / rootScale;
            solve.PalmFace = SafeNormal(Vector3.Transform(meetFace, toMineMeet), solve.PalmFace);
            solve.FingerWay = SafeNormal(Vector3.Transform(meetFingers, toMineMeet), solve.FingerWay);
            solve.Surface = solve.PalmTarget;
            solve.OnSkin = true;
            hold.Joined.MeetLead = meetLead;
            hold.Joined.MeetShape = meetShape;
            hold.Joined.MeetElbow = meetElbow;
            hold.Joined.MeetOnBody = meetShape != null && meetKind >= 0 && HoldPoseData.HoldKinds[meetKind].OnBody;
        }
    }

    /// <summary>The shaft as its skin has it, where the hand is.</summary>
    private unsafe void AimRoundShaft(HandSolve solve, SkinCloud skinCloud) {
        var set = solve.Set;
        var (body, dt, rootTurn, rootScale) = (set.Body, set.Dt, set.RootTurn, set.RootScale);
        var pose = set.Pose;
        var (hold, side) = (solve.Hold, solve.Side);
        var tube = solve.Tube.GetValueOrDefault();   // (as AimAtShaft had it)
        // the penis: its cross-section where the hand is, from the skin points that far along it
        // (a stroking hand: not the ring of skin points round it - that hops from one ring of them to the next as
        // it slides; the shaft's own smooth line, as posed this frame)
        if(!hold.Stroking && old.PenisRing(skinNow, hold, skinCloud, out var ringCentre, out var ringAxis, out var ringRadius)) {
            tube = tube with { At = solve.ToMine(ringCentre), Dir = SafeNormal(solve.TurnToMine(ringAxis), tube.Dir), Radius = ringRadius * solve.HeldScale.Y / MathF.Max(rootScale.Y, 0.01f) };
            var shaftZ = tube.Dir;
            ShaftFrame(hold, rootTurn, shaftZ, out var shaftX, out var shaftY);
            solve.Tube = tube;
            var gripMirror = side == 0 ? -1f : 1f;
            // the palm on the same side of it as in the animation, flat against it; the fingers round it
            var radial = SafeNormal(shaftX * GripOffset.X * gripMirror + shaftY * GripOffset.Y, -shaftX * gripMirror);
            solve.FingerWay = SafeNormal(shaftX * GripFingers.X * gripMirror + shaftY * GripFingers.Y + shaftZ * GripFingers.Z, solve.FingerWay);
            // (made for where your arm comes from - see ShaftGripFromArm)
            var armGrip = ShaftGripFromArm(hold, side, tube.At, shaftZ, shaftX, shaftY, solve.Shoulder, out var armRadial, out _, out var armFingers);
            if(armGrip) {
                radial = armRadial;
                solve.FingerWay = armFingers;
            }
            // (the penis has its own hand distance - 0: the palm right on it - not the general one)
            solve.PalmTarget = tube.At + radial * (tube.Radius + solve.PalmDepth + config.PenisHandDistance * solve.Unit);
            if(armGrip) solve.PalmTarget -= solve.FingerWay * GripAlongPalm(body, pose, side, 2f * tube.Radius);
            solve.PalmFace = -radial;
            solve.FingerThick = FingerThickness * solve.HandGrow;
            solve.Surface = tube.At + radial * tube.Radius;
            solve.OnSkin = true;
        }
        // (a stroking hand: round the mesh as a held one is - the skin's own middle where the hand is, which way
        // it runs there and how thick it is - only how far along it stays the stroke's own smooth line. Eased as
        // it slides, kept in the shaft owner's own frame: nothing trails them moving, nothing hops)
        else if(hold.Stroking) {
            var strokeLine = solve.FromMine(tube.At);
            if(old.PenisRing(skinNow, hold, skinCloud, out var meshCentre, out var meshAxis, out var meshRadius)) {
                if(Vector3.Dot(solve.TurnToMine(meshAxis), tube.Dir) < 0) meshAxis = -meshAxis;
                var meshOff = meshCentre - strokeLine;
                meshOff -= meshAxis * Vector3.Dot(meshOff, meshAxis);   // (square to it: how far along is the stroke's)
                if(meshOff.Length() > 0.05f) meshOff = Vector3.Normalize(meshOff) * 0.05f;
                var meshWant = meshRadius * solve.HeldScale.Y / MathF.Max(rootScale.Y, 0.01f);
                if(hold.Grip.StrokeThick != 0) meshWant = MathF.Max(0.004f, meshWant + hold.Grip.StrokeThick / MathF.Max(rootScale.Y, 0.01f));
                var meshEase = hold.Grip.StrokeMeshKnown ? MathF.Min(1f, dt * 12f) : 1f;
                hold.Grip.StrokeOff += (meshOff - hold.Grip.StrokeOff) * meshEase;
                hold.Grip.StrokeAxis = hold.Grip.StrokeMeshKnown ? SafeNormal(hold.Grip.StrokeAxis + (meshAxis - hold.Grip.StrokeAxis) * meshEase, meshAxis) : meshAxis;
                hold.Grip.StrokeRadius = hold.Grip.StrokeMeshKnown ? hold.Grip.StrokeRadius + (meshWant - hold.Grip.StrokeRadius) * MathF.Min(1f, dt * 8f) : meshWant;
                hold.Grip.StrokeMeshKnown = true;
            }
            if(hold.Grip.StrokeMeshKnown) {
                tube = tube with { At = solve.ToMine(strokeLine + hold.Grip.StrokeOff), Dir = SafeNormal(solve.TurnToMine(hold.Grip.StrokeAxis), tube.Dir), Radius = hold.Grip.StrokeRadius };
                solve.Tube = tube;
                solve.FingerThick = FingerThickness * solve.HandGrow;
                solve.OnSkin = true;
                if(solve.DirectedGrip) return;
                var radialNow = -solve.PalmFace;
                radialNow = SafeNormal(radialNow - tube.Dir * Vector3.Dot(radialNow, tube.Dir), radialNow);
                solve.PalmFace = -radialNow;
                solve.PalmTarget = tube.At + radialNow * (tube.Radius + solve.PalmDepth + config.PenisHandDistance * solve.Unit);
                if(solve.ShaftArmGrip) solve.PalmTarget -= solve.FingerWay * GripAlongPalm(body, pose, side, 2f * tube.Radius);
                solve.Surface = tube.At + radialNow * tube.Radius;
            }
        }
    }

    /// <summary>Breasts, a butt, plain skin - your own or another's, the head included: on the spot of the skin it landed on.</summary>
    private unsafe void AimOnSkin(HandSolve solve, SkinCloud skinCloud) {
        var set = solve.Set;
        var (actor, dt) = (set.Actor, set.Dt);
        var pose = set.Pose;
        var (hold, upper, def) = (solve.Hold, solve.Upper, solve.Def);
        // breasts / butt: stuck to the skin points it landed on (landing again when the butt's wheel slides it)
        var slide = def.Kind == ZoneKind.Butt ? solve.HandDistance : 0;
        // the surface on: on the skin's surface instead (AnchorSurface) - resting on the skin and the parts alike -
        // once it's there (built when first needed), and landed again when it's dropped or built anew; it can't
        // serve: the points
        // (read once: it may go from another thread any time)
        var surfaceNow = config.SurfaceSkin ? skinCloud.Surface : null;
        var onSurface = hold.Spot.SurfMesh != null && hold.Spot.SurfMesh == surfaceNow && hold.Spot.SurfCloud == skinCloud;
        // (a hand on it - yours, a pair's, letting go, its part's circle not found this frame: in use, not dropped
        // for the surfaces past SurfacesKept - RequestSurface's stamp alone missed those)
        if(onSurface) skinCloud.SurfaceUsedAt = Environment.TickCount64;
        var onPoints = hold.Spot.Anchor != null && hold.Spot.AnchorCloud == skinCloud;
        // (on the points with a surface there now: tried on it - once for each surface)
        var landAgain = hold.Spot.AnchorWheel != slide || (surfaceNow != null ? !onSurface && (!onPoints || hold.Spot.SurfTried != surfaceNow) : !onPoints);
        // (a pair's hand some way off doesn't land - on the surface or the points: not even looked for, and not
        // tried yet - drawn in full again, it lands)
        if(landAgain && !solve.Set.Cheap) LandOnSkin(solve, skinCloud, surfaceNow, slide, onSurface, onPoints);
        // the glide fades out: then it's exactly on the skin again
        // (a spring, not a plain fade: it keeps its speed from one landing to the next - dragged with the middle
        // button, it slides on smoothly instead of a jump and a slowdown every few frames)
        var glideDt = Math.Clamp(dt, 0, 0.1f);
        var fade = MathF.Exp(-glideDt * GlideSpring);
        var push = (hold.Spot.SpotLagSpeed + hold.Spot.SpotLag * GlideSpring) * glideDt;
        hold.Spot.SpotLagSpeed = (hold.Spot.SpotLagSpeed - push * GlideSpring) * fade;
        hold.Spot.SpotLag = (hold.Spot.SpotLag + push) * fade;
        fade = MathF.Exp(-glideDt * GlideSpeed);
        hold.Spot.FacingBlend = 1 - (1 - hold.Spot.FacingBlend) * fade;
        var anchored = AnchoredNow(solve, out var spot, out var facing);
        // (the skin not found this frame - dragged onto where no hand can rest (the hair, an edge), or its points not
        // read: where it last was on the skin, kept. Not the zone's own spot - for plain skin that's down by the
        // hips: a hand moved about on your head dropped to your hip and back)
        if(anchored) { hold.Spot.SkinSpot = spot; hold.Spot.SkinFacing = facing; hold.Spot.HasSkinSpot = true; }
        else if(hold.Spot.HasSkinSpot) { spot = hold.Spot.SkinSpot; facing = hold.Spot.SkinFacing; anchored = true; }
        if(anchored) {
            solve.LandedAt = solve.ToMine(spot);
            spot += hold.Spot.SpotLag;
            if(hold.Spot.FacingBlend < 1 && hold.Spot.FacingFrom != Vector3.Zero)
                facing = SafeNormal(Vector3.Lerp(hold.Spot.FacingFrom, facing, hold.Spot.FacingBlend), facing);
            var spotMine = solve.ToMine(spot);
            var outMine = SafeNormal(solve.TurnToMine(facing), -solve.PalmFace);
            var faceWas = solve.PalmFace;
            var fingersWere = solve.FingerWay;
            var shoulderRead = Read(pose, upper, out var shoulderAtNow, out _);
            // the aim of a hold on a spot of the skin (your model space): where the palm goes, turned how
            (Vector3 Palm, Vector3 Face, Vector3 Fingers) AimOn(Vector3 onSkinAt, Vector3 outward) {
                var target = onSkinAt + outward * (solve.PalmDepth + solve.Wheel);
                // yourself: the example's palm, mostly flat on the skin; someone else: flat on their skin
                var face = hold.Actor == actor && !solve.Touch && !solve.CrossingPart ? SafeNormal(Vector3.Lerp(faceWas, -outward, 0.75f), -outward) : -outward;
                var fingers = fingersWere;
                if(solve.Touch && shoulderRead) TouchAim(solve, skinCloud, onSkinAt, shoulderAtNow, outward, ref target, ref face, ref fingers);
                else if(hold.Actor != actor && shoulderRead) {
                    // someone else: the fingers carry on the way your arm reaches (the wrist stays fairly
                    // straight), leaning down or up by where the part is against your own chest
                    var reachWay = SafeNormal(onSkinAt - shoulderAtNow, fingers);
                    // below your chest: the fingers point down; above it: up (smoothly in between)
                    var flipAt = shoulderAtNow.Y + (def.Kind == ZoneKind.Butt ? config.FlipHeightButt : config.FlipHeightBreasts) / 100f;
                    var lean = Vector3.UnitY * Math.Clamp((onSkinAt.Y - flipAt) / MathF.Max(config.FlipBlend / 100f, 0.01f), -1f, 1f);
                    var wanted = SafeNormal(reachWay * 0.5f + lean * 0.5f, fingers);
                    fingers = SafeNormal(wanted - outward * Vector3.Dot(wanted, outward), fingers);
                }
                return (target, face, fingers);
            }
            (solve.PalmTarget, solve.PalmFace, solve.FingerWay) = AimOn(spotMine, outMine);
            solve.Contact.Touch();
            solve.FingerThick = FingerThickness * solve.HandGrow;
            solve.Surface = spotMine;
            solve.OnSkin = true;
        }
    }

    /// <summary>The hand put on a spot of the skin, clicked or its part's, and what's left of the way there from the last one.</summary>
    private unsafe void LandOnSkin(HandSolve solve, SkinCloud skinCloud, SurfaceMesh? surfaceNow, float slide, bool onSurface, bool onPoints) {
        var set = solve.Set;
        var (actor, local, rootAt, rootTurn, rootScale) = (set.Actor, set.Local, set.RootAt, set.RootTurn, set.RootScale);
        var (hold, def) = (solve.Hold, solve.Def);
        // (moving from one spot to another: where it was, to glide over from)
        Vector3 oldSpot = default, oldFacing = default;
        var hadSpot = (onSurface || onPoints) && AnchoredNow(solve, out oldSpot, out oldFacing);
        // land where the grip puts it; the butt's wheel then slides that spot along the skin, forward /
        // back across the cheek (+: back), and lands again there
        // where it lands: the spot you clicked on the skin (as it is now), else where the grip puts it
        // (someone else, not clicked on the skin: the middle of the part - its circle's spot; your own
        // grip's spot is for reaching round yourself)
        // (the balls: always where the cupping hand goes - under them - not their middle)
        var landAt = hold.Actor == actor || def.Kind == ZoneKind.Balls ? solve.FromMine(solve.PalmTarget)
            : solve.FromMine(Vector3.Transform(hold.Part.SurfaceWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale);
        // (resting on the skin: only ever where it was clicked. That point not readable just now (its bones in
        // another skeleton - the head's, the ears' - not in step this frame), it landed where the zone's own
        // spot is: down by the hips - a hand moved about on the head went to the hip. The nearest skin to it
        // that can be read instead; none: it stays where it is)
        var landOk = true;
        if(hold.Spot.ClickedVertex >= 0 && hold.Spot.ClickedCloud == skinCloud && hold.Spot.ClickedVertex < skinCloud.Vertices.Count) {
            var clickPose = Pose(hold.Actor, out _);
            var clicked = skinCloud.Vertices[hold.Spot.ClickedVertex];
            if(clickPose != null && skinNow.SkinPointNow(BodyFor(hold.Actor), clickPose, skinCloud, clicked, out var clickedAt, out _))
                landAt = clickedAt;
            else if(def.Kind == ZoneKind.Skin) {
                var restOff = 0f;
                var fromDefault = landAt;
                landOk = clickPose != null && skinNow.NearestReadable(BodyFor(hold.Actor), clickPose, skinCloud, clicked, out landAt, out restOff);
                if(!landOk) landAt = fromDefault;
                if(LoggingOn && local) Log.Trace("hands", $"touch: the clicked skin point {hold.Spot.ClickedVertex} ({clicked.PartBone}, {clicked.Kind}, {clicked.Area}) can't be read now - {(landOk ? $"the nearest that can, {restOff * 100:0.0} cm from it" : "none near it either: the hand stays")}");
            }
        } else if(def.Kind == ZoneKind.Skin && hold.Spot.ClickedVertex >= 0) {
            landOk = !onSurface && !onPoints;
            if(LoggingOn && local) Log.Warning($"[hands] touch: the clicked skin point {hold.Spot.ClickedVertex} isn't of the skin in use (other skin {hold.Spot.ClickedCloud != skinCloud}, of {skinCloud.Vertices.Count})");
        }
        var landed = false;
        if(!landOk && (onSurface || onPoints)) {   // (as it is, till the next spot)
            hold.Spot.AnchorWheel = slide;
            hold.Spot.SurfTried = surfaceNow;
        } else {
            if(surfaceNow != null) {
                hold.Spot.SurfTried = surfaceNow;
                landed = old.AnchorSurface(skinNow, hold, skinCloud, surfaceNow, def.Kind, landAt, solve.FromMine(solve.Shoulder));
            }
            // (on the points: off the surface - unless they can't serve either, then it stays where it was)
            if(!landed && old.AnchorHand(skinNow, hold, skinCloud, def.Kind, landAt)) {
                landed = true;
                hold.Spot.SurfMesh = null;
                hold.Spot.LandedHow = "points";
            }
        }
        if(landed) {
            hold.Spot.AnchorWheel = slide;
            if(slide != 0 && AnchoredNow(solve, out var baseSpot, out var baseFacing)) {
                var forwardThere = Vector3.Transform(Vector3.Transform(solve.PartForward, rootTurn), Quaternion.Inverse(solve.HeldTurn));
                var slideWay = SafeNormal(forwardThere - baseFacing * Vector3.Dot(forwardThere, baseFacing), forwardThere);
                var slidAt = baseSpot - slideWay * slide / MathF.Max(solve.HeldScale.Y, 0.01f);
                // (on the surface: the surface nearest there of the skin round the landing - never another layer;
                // none there: the landing it slid from stays, not the points)
                if(hold.Spot.SurfMesh != null) old.AnchorSurface(skinNow, hold, skinCloud, hold.Spot.SurfMesh, def.Kind, slidAt, solve.FromMine(solve.Shoulder), slid: true);
                else old.AnchorHand(skinNow, hold, skinCloud, def.Kind, slidAt);
            }
            // glide over from the old spot (what's left of it is added on, fading out)
            if(hadSpot && AnchoredNow(solve, out var newSpot, out var newFacing)) {
                hold.Spot.SpotLag += oldSpot - newSpot;
                hold.Spot.FacingFrom = SafeNormal(Vector3.Lerp(oldFacing, newFacing, hold.Spot.FacingBlend), newFacing);
                hold.Spot.FacingBlend = 0;
            }
        }
    }

    /// <summary>Where the spot it landed on is this frame, on the surface or the skin's points.</summary>
    private bool AnchoredNow(HandSolve solve, out Vector3 at, out Vector3 face) => solve.Hold.Spot.SurfMesh != null
        ? old.SurfaceAnchorNow(skinNow, solve, out at, out face) : old.AnchorNow(skinNow, solve, out at, out face);

    /// <summary>Flat on the skin under the whole palm. Put down there: the area's shape, else the arm's way
    /// (round a rounded part). Slid there: the fingers go on the way they were going, even across areas.</summary>
    private unsafe void TouchAim(HandSolve solve, SkinCloud skinCloud, Vector3 onSkinAt, Vector3 shoulderAt, Vector3 outward, ref Vector3 target, ref Vector3 face, ref Vector3 fingers) {
        var set = solve.Set;
        var (actor, dt, rootScale) = (set.Actor, set.Dt, set.RootScale);
        var (hold, side) = (solve.Hold, solve.Side);
        var reachOn = SafeNormal(onSkinAt - shoulderAt, fingers);
        // the area's hand shape (cheek, head, shoulder, back...): its fingers' way on that body
        // (someone else: from in front of them, behind or beside - each its own hand shapes)
        var approach = hold.Actor != actor ? TouchPresets.ApproachOf(actor, hold.Actor, set.Pose.Stance) : 0;
        var clickedHere = hold.Spot.ClickedVertex >= 0 && hold.Spot.ClickedCloud == skinCloud && hold.Spot.ClickedVertex < skinCloud.Vertices.Count;
        if(hold.Spot.PresetVertex != hold.Spot.ClickedVertex || hold.Spot.PresetApproach != approach) {
            hold.Spot.PresetVertex = hold.Spot.ClickedVertex;
            hold.Spot.PresetApproach = approach;
            hold.Spot.Preset = clickedHere
                ? TouchPresets.PresetFor(skinCloud, skinCloud.Vertices[hold.Spot.ClickedVertex], approach, out hold.Spot.PresetSide, hold.Actor != actor, side) : null;
        }
        var shape = hold.Spot.Preset;
        var shapeSide = hold.Spot.PresetSide;
        var (outwardSpot, reachSpot) = (outward, reachOn);
        var bodyFrame = BodyFrameNow(hold.Actor, out var bodyLeft, out var areaUp, out var bodyForward);
        // (a hand shape's way here, flat on the spot's skin; null: none. Where the shape's way is nearly along
        // the skin's facing - the tummy's on the side of the waist - its flat part pointed anywhere, 30 degrees a
        // frame along a slide: there the arm's way instead, smoothly - and where that's along the facing too,
        // the way in use - HandWay.OnSkin)
        var inUse = hold.Arm.SmoothFingers != Vector3.Zero ? hold.Arm.SmoothFingers : fingers;
        var armFlat = HandWay.OnSkin(reachSpot, outwardSpot, inUse);
        Vector3? WayOf(TouchPreset? preset, int presetSide) {
            if(preset == null || !bodyFrame) return null;
            var d = presetSide == 0 ? preset.Dir : new Vector3(-preset.Dir.X, preset.Dir.Y, preset.Dir.Z);
            return HandWay.OnSkin(solve.TurnToMine(bodyLeft * d.X + areaUp * d.Y + bodyForward * d.Z), outwardSpot, armFlat);
        }
        var choice = hold.Spot.Way;
        var roundWas = hold.Spot.RoundWayWas;
        var at = clickedHere ? skinCloud.Vertices[hold.Spot.ClickedVertex].Rest : choice.At;
        var jumped = Vector3.Distance(at, choice.At) >= HandWay.Jump;
        if(jumped) roundWas = default;
        // (on someone else: unless it'd twist the wrist right round)
        var kept = !jumped && choice.Started && choice.Now.Preset == shape && choice.Now.Side == shapeSide ? choice.Now.Gate : (bool?)null;
        var gate = shape != null && (hold.Actor == actor || WayOf(shape, shapeSide) is { } shapeWay &&
            Vector3.Dot(shapeWay, reachSpot) > (kept is { } wasOn ? (wasOn ? -0.4f : -0.2f) : -0.3f));
        HandWay.Step(ref choice, (shape, shape == null ? 0 : shapeSide, gate), at, dt);
        // (a leg with no hand shape of its own: the fingers along the leg - the way the arm reaches, laid on the skin;
        // where that's nearly straight into the skin, hip to knee. Not turned to go round it: on the outside
        // of a standing thigh that way is forward, and the hand lay across the leg with the wrist bent over)
        var legBone = choice.Now.Preset == null && clickedHere ? skinCloud.Vertices[hold.Spot.ClickedVertex].PartBone : string.Empty;
        var onLeg = legBone.StartsWith("j_asi_a", StringComparison.Ordinal) || legBone.StartsWith("j_asi_b", StringComparison.Ordinal);
        if(solve.Contact.Around(onSkinAt, outward, 0.05f / MathF.Max(rootScale.Y, 0.01f), out var skinFacing, out var roundWay, out var roundness)) {
            outward = SafeNormal(Vector3.Lerp(outward, skinFacing, 0.7f), outward);
            target = onSkinAt + outward * (solve.PalmDepth + solve.Wheel);
            face = -outward;
            if(!choice.Sliding && !onLeg) {
                roundWay = HandWay.RoundWay(roundWay, reachOn, roundWas);
                if(roundWay != Vector3.Zero) roundWas = roundWay;
                reachOn = SafeNormal(Vector3.Lerp(reachOn, roundWay, roundness * 0.85f), reachOn);
            }
        }
        if(onLeg && !choice.Sliding) {
            var legSide = legBone.EndsWith("_l", StringComparison.Ordinal) ? "l" : "r";
            var targetBody = HandBody(hold.Actor);
            if(ModelPoint(hold.Actor, targetBody, "j_asi_a_" + legSide, out var hipAt) && ModelPoint(hold.Actor, targetBody, "j_asi_c_" + legSide, out var kneeAt)) {
                var alongLeg = SafeNormal(solve.TurnToMine(kneeAt - hipAt), reachOn);
                alongLeg = SafeNormal(alongLeg - outward * Vector3.Dot(alongLeg, outward), alongLeg);
                var flatReach = reachOn - outward * Vector3.Dot(reachOn, outward);
                // (whichever way along the leg the arm comes: toward the knee reaching down, the hip reaching up)
                if(Vector3.Dot(alongLeg, flatReach) < 0) alongLeg = -alongLeg;
                var byReach = Math.Clamp((flatReach.Length() - 0.25f) / 0.35f, 0f, 1f);
                // (mostly along the leg - the reach only leans it)
                reachOn = SafeNormal(Vector3.Lerp(alongLeg, SafeNormal(flatReach, alongLeg), byReach * 0.35f), alongLeg);
            }
        }
        Vector3 FingersOf((TouchPreset? Preset, int Side, bool Gate) way) =>
            way.Gate && WayOf(way.Preset, way.Side) is { } shaped ? shaped : HandWay.OnSkin(reachOn, outward, inUse);
        if(choice.Sliding) {
            // (nothing eased yet: this frame's pose to go by)
            var first = hold.Arm.SmoothFace == Vector3.Zero || hold.Arm.SmoothFingers == Vector3.Zero;
            var was = first ? FingersAcrossPalm(solve.FingerWay, solve.PalmFace, solve.PalmTarget, solve.Shoulder) : hold.Arm.SmoothFingers;
            fingers = HandWay.Carry(was, first ? solve.PalmFace : hold.Arm.SmoothFace, face, reachSpot, dt, ref choice.WristSign);
            solve.Carried = true;
        } else if(choice.Turned >= 1) fingers = FingersOf(choice.Now);
        else fingers = SafeNormal(HandWay.Blended(FingersOf(choice.From), FingersOf(choice.Now), outward, choice.Turned, ref choice.TurnSign), fingers);
        hold.Spot.Way = choice;
        hold.Spot.RoundWayWas = roundWas;
    }
}
