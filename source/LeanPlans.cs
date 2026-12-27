using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ape.Posing;
using static GrabbySlappy.LeanFingers;
using static GrabbySlappy.LeanSpots;

namespace GrabbySlappy;

/// <summary>Evaluates candidate hand and grip orientations to plan reachable flat-surface and bar leans.</summary>
internal sealed class LeanPlans(Leans leans, LeanPoses poses, StandingBody standing, PropHands propHands, Grips grips) {
    internal const float LeanSlack = .03f;                        // (metres short that don't show)

    /// <summary>...once the body's gone up to that wrist, or that spot (StandingBody).</summary>
    private (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? LeanArmTo(nint who, int side, in RpArmView arm, Vector3 wrist, float keep, bool upright, bool wall, bool goesOn = false) =>
        LeanPoses.LeanArm(who, side, arm) is { } now ? standing.ArmTo(who, side, now, wrist, keep, upright, wall, goesOn) : null;

    /// <summary>The way the fingers go on it, easiest for that arm: up a wall, away from you on a table, round a post - unless that's a strain, or something
    /// stands there. Short: how much it lacks to get there, as far as you go for it. Back: how far back along itself it's clear of that.</summary>
    private (Vector3 Way, float Short, float Cost, float Back)? LeanFingersFor(nint who, int side, in RpArmView arm, LeanSpot on, float turn, bool goesOn) {
        var (at, out_) = (on.At, on.Out);
        if(LeanArmTo(who, side, arm, at + out_ * .02f, on.Keep, on.Pole, on.Wall, goesOn) is not { } b) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        var toTable = HandPlace.Arm / (arm.Length * b.Scale);
        var sole = poses.LeanSoleFor(who, side, arm.Form);
        Vector3 spot = Own(at - b.Shoulder), facing = Own(out_);
        var flat = new Vector3(at.X - b.Shoulder.X, 0, at.Z - b.Shoulder.Z);
        var ahead = SafeNormal(flat, Vector3.Transform(Vector3.UnitZ, b.Frame));
        var wish = on.Post != default ? Vector3.Cross(on.Post, out_) is var across && Vector3.Dot(across, Vector3.Transform(new Vector3(-b.Outward, 0, 0), b.Frame)) < 0 ? -across : across : MathF.Abs(out_.Y) < .6f ? Vector3.UnitY : ahead;
        var first = SafeNormal(wish - out_ * Vector3.Dot(wish, out_), SafeNormal(ahead - out_ * Vector3.Dot(ahead, out_), Vector3.UnitX));
        // (what stands up round it: the back of a counter, a cup, a sill)
        var stands = new List<Vector3>();
        if(on.Post == default) foreach(var p in on.Points) if(Vector3.Dot(p - at, out_) is > .022f and < .30f) stands.Add(p - at);
        // (each way there is, and what's against it whatever the arm's like)
        const int ways = 24;
        Span<(Vector3 Way, float Over, float Into)> all = stackalloc (Vector3, float, float)[ways];
        Span<ArmGuideWay> hands = stackalloc ArmGuideWay[ways];
        for(var i = 0; i < ways; i++) {
            var k = i - 11;
            var way = Vector3.Transform(first, Quaternion.CreateFromAxisAngle(out_, k * 15 * MathF.PI / 180));
            var (wrist, f, n) = LeanWrist(spot, facing, Own(way), knuckles, sole);
            // (what's past it: as near as it comes)
            var over = MathF.Max(0, wrist.Length() - .975f * arm.Length * b.Scale);
            if(over > 0) wrist = ArmPlacer.Within(default, wrist, .97f * arm.Length * b.Scale);
            // (into something: that much back)
            var into = 0f;
            var aside = Vector3.Cross(out_, way);
            foreach(var p in stands) if(MathF.Abs(Vector3.Dot(p, aside)) < .48f * knuckles && Vector3.Dot(p, way) is var far && far > -.6f * knuckles && far < 1.45f * knuckles) into = MathF.Max(into, 1.45f * knuckles - far);
            all[i] = (way, over, into);
            hands[i] = new(HandPlace.Goal(HandPlace.Shoulder + wrist * toTable, f, n), .16f * MathF.Abs(k * 15) + 500 * over + 260 * MathF.Min(into, .10f) + (into > .10f ? 40 : 0));
        }
        var best = HandPlace.Guide.Easiest(hands, propHands.RpArmSheet(who, side), out var least);
        if(best < 0) return null;
        var (found, lacks, clear) = all[best];
        // (behind you: an arm goes there, but not to lean on anything)
        if(spot.Z < -.30f * arm.Length * b.Scale) lacks += .2f;
        return (Vector3.Transform(found, Quaternion.CreateFromAxisAngle(out_, turn)), lacks, least, MathF.Min(clear, .10f));
    }

    /// <summary>Round a bar: the way round that's easiest for that arm, either end of it up. Null: it doesn't get there.</summary>
    private (Vector3 Along, Vector3 Side, float Short, float Cost)? LeanRoundFor(nint who, int side, in RpArmView arm, LeanSpot bar, float turn, bool goesOn) {
        if(LeanArmTo(who, side, arm, bar.At + bar.Out * .05f, bar.Keep, bar.Pole, false, goesOn) is not { } b || arm.Form is not { } form) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        var toTable = HandPlace.Arm / (arm.Length * b.Scale);
        var grip = Own(bar.At - b.Shoulder);
        if(!poses.LeanRoundReady(bar.Thick, form, knuckles)) return null;   // (a moment, the first time)
        var hold = grips.For(LeanRoundHow(bar.Thick), form, knuckles, 1, 0);
        const int ways = 48;
        Span<(Vector3 Along, Vector3 Round, float Over)> all = stackalloc (Vector3, Vector3, float)[ways];
        Span<ArmGuideWay> hands = stackalloc ArmGuideWay[ways];
        for(var i = 0; i < ways; i++) {
            hands[i] = new(default, float.PositiveInfinity);
            if(bar.Upright && i >= 24) continue;              // (a glass: thumb up)
            var along = Own(bar.Along) * (i < 24 ? 1f : -1f);
            var round = Vector3.Transform(RpAcross(along, Vector3.UnitY, Vector3.UnitZ), Quaternion.CreateFromAxisAngle(along, i % 24 * MathF.PI / 12));
            var (w, f, n) = hold.Hand(grip, along, round, knuckles);
            var over = MathF.Max(0, w.Length() - .975f * arm.Length * b.Scale);
            if(over > 0) w = ArmPlacer.Within(default, w, .97f * arm.Length * b.Scale);
            all[i] = (along, round, over);
            // (the palm from your own side of it, or from above: not reaching round behind it)
            hands[i] = new(HandPlace.Goal(HandPlace.Shoulder + w * toTable, f, n),
                Math.Max(0, .25f - Vector3.Dot(-n, SafeNormal(-grip, -Vector3.UnitZ))) * 14 + Math.Max(0, n.Y) * 8 + 500 * over);
        }
        var best = HandPlace.Guide.Easiest(hands, propHands.RpArmSheet(who, side), out var least);
        if(best < 0) return null;
        var (bestAlong, bestRound, lacks) = all[best];
        Vector3 World(Vector3 way) => Vector3.Transform(PlacedHands.OwnSide(way, b.Outward), b.Frame);
        var axis = World(bestAlong);
        if(grip.Z < -.30f * arm.Length * b.Scale) lacks += .2f;
        return (axis, Vector3.Transform(World(bestRound), Quaternion.CreateFromAxisAngle(axis, turn)), lacks, least);
    }

    /// <summary>How that hand would be on it. Null: it can't be told yet. lean.Short: how far it is from getting there.</summary>
    internal LeanHand? LeanPlan(nint who, int side, in RpArmView arm, LeanSpot spot, float turn) {
        if(arm.Form is not { } form) return null;
        var goesOn = leans.Rests(who, side);
        if(spot.Thick <= 0 && spot.Points.Length < 12 && LeanSheet(spot.At, spot.Out) is var sheet) spot = spot with { Points = sheet.Points, Facing = sheet.Facing };
        var lean = LeanHand.Plan(spot, turn);
        if(LeanArmTo(who, side, arm, spot.At, spot.Keep, spot.Pole, spot.Wall, goesOn) is not { } b) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        Vector3 World(Vector3 way) => Vector3.Transform(PlacedHands.OwnSide(way, b.Outward), b.Frame);
        var knuckles = arm.HandLength * b.Scale;
        Vector3 wrist, f, n;
        float[]? bends = null;
        if(spot.Thick > 0) {
            if(LeanRoundFor(who, side, arm, spot, turn, goesOn) is not { } round) return null;
            lean.Round(spot.Thick, round);
            (wrist, f, n) = grips.For(LeanRoundHow(spot.Thick), form, knuckles, 1, 0).Hand(Own(spot.At - b.Shoulder), Own(lean.Along), Own(lean.Fingers), knuckles);
        } else {
            if(LeanFingersFor(who, side, arm, spot, turn, goesOn) is not { } way) return null;
            lean.Across(way);
            (wrist, f, n) = LeanWrist(Own(lean.At - b.Shoulder), Own(spot.Out), Own(lean.Fingers), knuckles, poses.LeanSoleFor(who, side, form));
            // what's there, as the hand has it
            var thumb = Vector3.Cross(n, f);
            Vector3 In(Vector3 v) => new(Vector3.Dot(v, f), Vector3.Dot(v, n), Vector3.Dot(v, thumb));
            bends = LeanHand.BendsOn(form, Array.ConvertAll(spot.Points, p => In(Own(p - b.Shoulder) - wrist) / knuckles), Array.ConvertAll(spot.Facing, w => In(Own(w))));
        }
        lean.Aim(b.Shoulder + World(wrist), World(f), World(n), bends);
        b = standing.ArmPlanned(who, side, b, lean, goesOn);
        // (its far side, from here: not through it)
        if(spot.Thick <= 0 && spot.Out.Y <= .5f && Vector3.Dot(b.Shoulder - spot.At, spot.Out) < (spot.Post == default ? .04f : -.04f) * b.Scale) lean.OnFarSide();
        return lean;
    }

    /// <summary>...and it goes there, if it gets there.</summary>
    internal bool LeanPut(nint who, int side, in RpArmView arm, LeanHand lean, LeanSpot spot) =>
        LeanPut(who, side, arm, lean, spot, out _);

    // The click shows the same attempt if it fell short. A grip still being made can wait for the next try.
    internal bool LeanPut(nint who, int side, in RpArmView arm, LeanHand lean, LeanSpot spot, out LeanHand? plan) {
        plan = LeanPlan(who, side, arm, spot, lean.Turn);
        if(plan is not { Short: <= LeanSlack }) return false;
        lean.Take(plan, spot);
        if(lean.HasSurface && Root(who, out var rootAt, out _, out _)) lean.FindEdge(rootAt);
        return true;
    }
}
