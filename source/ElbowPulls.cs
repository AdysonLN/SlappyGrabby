using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>An arm as posed (model space), and its elbow's way off the line from the shoulder to the wrist (the chest's frame).
/// How far the elbow's swung by hand (radians, outward) and how far in and out it could be - an arm that's held to that.</summary>
internal readonly record struct ArmJoints(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Way, int Frame, float Swing, Vector2? Room);

/// <summary>An elbow, or a spot on the forearm, dragged with the mouse: round the line from the shoulder to the hand. Where it's asked to be is
/// kept here, by itself: the one that's drawn comes after it, and gone by that one, what was still to go was asked for again every frame - it went
/// far past, over to the other side and back. In the model's axes. (Upstream's ElbowPulls, ElbowTake and ElbowPulled.) Held by tests/ElbowDrag.</summary>
internal sealed class ElbowPulls {
    private const float JumpPace = 12;                // (radians a second: on to a much nearer spot further round)
    private const float JumpFrom = 32, HalfWorth = 12;   // (pixels: so much nearer it has to be; so much the wrong half counts as further off)
    private const float Nearby = .7f;                 // (radians: about as far as ElbowToward looks)
    private const float SettlePace = 6;               // (a second)

    private Vector3 way, line;    // (its way off the arm's line, as asked, and that line)
    private float angle, sign;    // (the angle asked for, outward; which way round that counts up)
    private float along;          // (the spot taken: how far down the forearm from the elbow)
    private Vector2 off;          // (the mouse off that spot as it was taken)
    private int facing;           // (the half it's on: 1 the camera's)
    private bool jumping;

    /// <summary>Taken hold of, as it's drawn. <paramref name="mouseOff"/>: the mouse off the spot that's taken.</summary>
    internal void Take(in ArmJoints arm, int side, float along, Vector2 mouseOff) {
        line = SafeNormal(arm.Wrist - arm.Shoulder, Vector3.UnitZ);
        var from = arm.Elbow - arm.Shoulder;
        way = SafeNormal(from - line * Vector3.Dot(from, line), Vector3.Zero);
        (angle, sign, this.along, off, facing, jumping) = (SwingWrap(arm.Swing), side == 0 ? 1 : -1, along, mouseOff, 0, false);
    }

    /// <summary>Anything to do this frame: the mouse has moved, or it's still on its way over to where that is.</summary>
    internal bool Goes(bool moved) => moved || jumping;

    /// <summary>The arm went only as far as this, for what was asked last: on from there - else it had to be dragged all the way back first.</summary>
    internal void Kept(float at) {
        var back = SwingWrap(at - angle);
        if(MathF.Abs(back) < 1e-3f) return;
        way = Vector3.Transform(way, Quaternion.CreateFromAxisAngle(line, back * sign));
        (angle, jumping) = (SwingWrap(at), false);
    }

    /// <summary>The angle it's to have now, no further than the arm goes. <paramref name="eye"/>: the camera; <paramref name="scale"/>: the UI's.</summary>
    internal float Pulled(in ArmJoints arm, Vector2 mouse, Func<Vector3, Vector2?> toScreen, Vector3? eye, float scale, float dt) {
        var goal = mouse - off;
        dt = Math.Clamp(dt, 0, .1f);
        var now = SafeNormal(arm.Wrist - arm.Shoulder, Vector3.UnitZ);
        var spot = Vector3.Lerp(arm.Elbow, arm.Wrist, along);
        var middle = arm.Shoulder + now * Vector3.Dot(spot - arm.Shoulder, now);
        var wide = Vector3.Distance(spot, middle);
        // (nearly straight: no way of its own to go by)
        if(wide < 1e-3f) { jumping = false; return angle; }
        var drawn = (spot - middle) / wide;
        // (the arm's gone on meanwhile: as far round it as it was)
        if(way != Vector3.Zero) way = Vector3.Transform(way, FromTo(line, now));
        way = SafeNormal(way - now * Vector3.Dot(way, now), drawn);
        line = now;
        // (there, by an arm that says how far it's really swung, but drawn beside it: where it goes by itself has changed - bit by bit after that)
        if(arm.Room != null && MathF.Abs(SwingWrap(arm.Swing - angle)) < .02f)
            Turn(MathF.Atan2(Vector3.Dot(Vector3.Cross(way, drawn), line), Vector3.Dot(way, drawn)) * (1 - MathF.Exp(-dt * SettlePace)));

        var sees = eye is { } from ? SafeNormal(from - middle, Vector3.Zero) : Vector3.Zero;
        var faces = Vector3.Dot(way, sees);
        if(MathF.Abs(faces) > .22f) facing = MathF.Sign(faces);
        var by = ElbowToward(arm.Shoulder, middle + way * wide, arm.Wrist, goal, toScreen, sees * (facing * HalfWorth * scale));
        // (nowhere near the mouse where that comes to rest, and there's a much nearer spot further round: on to that, the short way, not in one go)
        float here = Off(by), best = here, to = by;
        for(var k = 1; k < 24; k++) {
            var round = SwingWrap(k * MathF.Tau / 24);
            if(Off(round) is var there && there < best) (best, to) = (there, round);
        }
        var far = here - best > JumpFrom * scale;
        if(far) (by, facing) = (to, 0);
        if(far || jumping || MathF.Abs(by) > Nearby) {
            var step = Math.Clamp(by, -JumpPace * dt, JumpPace * dt);
            (jumping, by) = (far || step != by, step);
        }

        // (past half a turn it goes on counting: held to the limit it came to, not to the one across)
        var asked = angle + by * sign;
        var held = arm.Room is { } room && room.Y - room.X < MathF.Tau - .01f ? Math.Clamp(asked, room.X, room.Y) : asked;
        if(held != asked) jumping = false;
        Turn(by + (held - asked) * sign);
        return angle = SwingWrap(held);

        void Turn(float round) => way = Vector3.Transform(way, Quaternion.CreateFromAxisAngle(line, round));
        float Off(float round) => toScreen(middle + Vector3.Transform(way, Quaternion.CreateFromAxisAngle(line, round)) * wide) is { } at ? Vector2.Distance(at, goal) : 1e6f;
    }

    /// <summary>How far round the elbow (or a spot on the forearm) has to go to be nearest a spot on the screen: looked for near
    /// where it is, so it never jumps to the far side. (Radians, round the line from the shoulder to the wrist.)</summary>
    /// <param name="half">Seen from the side, there are two of it for every spot, one behind the other: toward the half it's on, as long as the other
    /// counts as further off (pixels).</param>
    private static float ElbowToward(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector2 goal, Func<Vector3, Vector2?> toScreen, Vector3 half) {
        var dir = SafeNormal(wrist - shoulder, Vector3.UnitZ);
        var middle = shoulder + dir * Vector3.Dot(elbow - shoulder, dir);
        var off = elbow - middle;
        if(off.LengthSquared() < 1e-6f) return 0;
        var across = Vector3.Cross(dir, off);
        var wide = off.Length();
        float Miss(float a) {
            var to = off * MathF.Cos(a) + across * MathF.Sin(a);
            if(toScreen(middle + to) is not { } at) return float.MaxValue;
            var wrong = MathF.Max(0, -Vector3.Dot(to, half) / wide);
            return Vector2.DistanceSquared(at, goal) + wrong * wrong;
        }
        const float step = 6 * MathF.PI / 180;
        float best = 0, least = Miss(0);
        for(var way = -1; way <= 1; way += 2) {
            // (downhill from here, one way and the other: each to its end before they're compared - where the two halves meet, steps as wide as
            // these told them apart by chance)
            float there = 0, lowest = Miss(0);
            for(var k = 1; k <= 7; k++) {
                var miss = Miss(way * k * step);
                if(miss >= lowest) break;
                (there, lowest) = (way * k * step, miss);
            }
            for(var fine = step / 2; fine > .002f; fine /= 2)
                for(var to = -1; to <= 1; to += 2) {
                    var miss = Miss(there + to * fine);
                    if(miss >= lowest) continue;
                    lowest = miss;
                    there += to * fine;
                    break;
                }
            if(lowest < least) (best, least) = (there, lowest);
        }
        return best;
    }
}
