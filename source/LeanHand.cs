using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using static GrabbySlappy.LeanFingers;
using static GrabbySlappy.LeanSpots;

namespace GrabbySlappy;

// A hand on whatever's there: a wall, a table, its edge, a rail. Taken hold of as a body is - the grab key and the hand's button, dragged along,
// kept by the hand lock. Where: by what's seen under the mouse (the scene's depth: RpSurface.cs), the game's collision only where that says
// nothing. The arm's the props' (RpProps.cs); each finger's closed till it touches what's under it.
internal sealed class LeanHand {
    private static readonly float[] LeanFlat = { 4, 2, 8, 12, 1, 7, 11, 2, 9, 13, 4, 12, 18 };
    private static readonly float[] LeanLoose = { 10, 14, 36, 50, 15, 38, 52, 17, 42, 57, 20, 47, 64 };
    internal static float[] Flat() => (float[])LeanFlat.Clone();
    internal static float[] Loose() => (float[])LeanLoose.Clone();

    // How the fingers of a hand that lies down close, degrees, each link past the one before it (the first: from straight along the palm).
    private static readonly FingerClosing Closes = new(Low: new(-14, 5, 2), High: new(56, 82, 46), Step: new(2.5f, 3, 4),
        Feel: new(16, 14, 6), Free: new(34, 16), Unseen: new(14, 7));   // (Unseen: past the last that's seen of it, it may go on: hardly bent)

    /// <summary>How far each finger closes before it's on something. points, facing: in the hand's own frame (x along the fingers, y out of the palm,
    /// z to the thumb), in palm lengths.</summary>
    internal static float[] BendsOn(RpHandForm hand, Vector3[] points, Vector3[] facing) {
        if(points.Length < 12) return Flat();
        var bends = Loose();
        var seen = new SeenPoints(points, facing, .447214f, .161245f);
        FingerMeasure Its(int finger) => new(hand.Root[finger], new(hand.Part[finger, 0], hand.Part[finger, 1], hand.Part[finger, 2]), default, hand.Three);
        for(var f = 1; f < 5; f++)
            if(HandShapes.Close(Its(f), LeanFan[f], Closes, RpHandForm.Skin, seen, out var bend)) (bends[f * 3 - 2], bends[f * 3 - 1], bends[f * 3]) = (bend.Degrees.X, bend.Degrees.Y, bend.Degrees.Z);
        var (one, two) = LeanThumb(0);
        if(HandShapes.LayThumb(Its(0), one, two, new(-24, 34, 3), .07f, seen) is { } rise) bends[0] = rise;
        return bends;
    }

    // The palm on it, which way the surface faces, which way the fingers go.
    // A bar's: its middle, and which way round it the hand is.
    internal Vector3 At { get; private set; }
    internal Vector3 Out { get; private set; }
    internal Vector3 Fingers { get; private set; }
    internal float Thick { get; private set; }                   // (a bar: half as thick as it is)
    internal Vector3 Along { get; private set; }
    internal Vector3 Wrist { get; private set; }                 // (the world's: its wrist, its fingers' way, its palm's)
    internal Vector3 HandWay { get; private set; }
    internal Vector3 PalmWay { get; private set; }
    private float[] Bends = Flat();                              // (the thumb's rise, then each finger's three: LeanFingers)
    internal ReadOnlySpan<float> FingerBends => Bends;
    private readonly float[] shape = new float[84];
    internal bool Wall => Thick <= 0 && MathF.Abs(Out.Y) <= .5f;   // (upright, and nothing to go over)
    internal bool Pole { get; private set; }                     // (the knees go either side of it)
    internal long Bar { get; init; }                             // (round a glass that stands there: RpAtTheBar.cs)
    internal bool Theirs { get; init; }
    internal float Level { get; private set; }                   // (a pair's: how far bent over it)
    private LeanSaid? said;

    internal float Turn { get; private set; }
    internal float Short { get; private set; }
    internal float Cost { get; private set; }
    internal float Swing { get; private set; }                   // (the elbow, clear of what it lies on)
    internal float Elbow { get; private set; }                   // (...as it's been put by hand: 0 by itself)
    internal float Keep { get; private set; }                    // (how far off it the hips stay, going up to it: SurfaceBody.cs)
    private Vector3 keepFor;                                     // (the spot its Keep was seen for)
    internal float Edge { get; private set; } = -1;              // (how far it goes on towards you from there; below 0: not known)
    private readonly HashSet<(int, int, int)> known = new();     // (where it's been seen to be, in little cubes: your hand may be in the way of it now)

    internal Vector3 Home { get; private set; }                  // (where it was put, slid along with you since: SurfaceBody.cs)
    internal Vector3 Stands => Home == Vector3.Zero ? At : Home;   // (...what they stand off goes by that)
    internal Vector3 Way { get; private set; }                   // (which way it is from them, level)
    private Vector3 wayFor;                                      // (for which spot)
    private bool stood;
    internal long SlidAt { get; private set; }

    internal bool Shown { get; private set; }
    internal Vector3 ShownAt { get; private set; }               // (eased)
    internal Vector3 ShownOut { get; private set; }
    internal Vector3 ShownFingers { get; private set; }
    internal Vector3 ShownAlong { get; private set; }
    private readonly float[] shownBends = new float[LeanBends];
    internal Vector3 LeftAt { get; private set; }                // (where it came from: round the corner between, not through it)
    internal Vector3 LeftOut { get; private set; }
    internal bool Going { get; private set; }
    private float farFor, goneFor;
    private (Vector3 At, Vector3 Off)? loose;                     // (let go of: the wrist off the shoulder then, the way off what it was on - the chest's)

    internal static LeanHand Plan(LeanSpot spot, float turn) => new() { Turn = turn, At = spot.At, Out = spot.Out, Keep = spot.Keep, Pole = spot.Pole };

    internal void Round(float thick, (Vector3 Along, Vector3 Side, float Short, float Cost) grip) =>
        (Fingers, Along, Thick, Short, Cost) = (grip.Side, grip.Along, thick, grip.Short, grip.Cost);

    internal void Across((Vector3 Way, float Short, float Cost, float Back) reach) {
        (Fingers, Short, Cost) = (reach.Way, reach.Short, reach.Cost);
        At -= reach.Way * reach.Back;
    }

    internal void Aim(Vector3 wrist, Vector3 fingers, Vector3 palm, float[]? bends) {
        (Wrist, HandWay, PalmWay) = (wrist, fingers, palm);
        if(bends != null) Bends = bends;
    }

    internal void AllowForReach(float lacks) => Short = MathF.Max(Short, lacks);
    internal void OnFarSide() => Short += .3f;
    internal void AddCost(float cost) => Cost += cost;

    internal bool Heard(LeanSaid words) => ReferenceEquals(said, words);
    internal void FromPair(LeanSaid words, Vector3 at, bool pole) {
        said = words;
        (At, Out, Fingers, Bends, Thick, Along) = (at, words.Out, words.Fingers, words.Bends, words.Thick, words.Along);
        (Keep, Level, Pole, Wrist, Elbow) = (words.Keep, words.Level, pole, Vector3.Zero, words.Elbow);
    }
    internal void LocateWrist(Vector3 wrist) => Wrist = wrist;

    internal void Take(LeanHand plan, LeanSpot spot) {
        // (over to another side of it: from here)
        if(Shown && (Vector3.Dot(Out, plan.Out) < .9f || LeftOut == Vector3.Zero)) (LeftAt, LeftOut) = (ShownAt, ShownOut);
        (At, Out, Fingers, Bends, Thick, Along, Wrist, HandWay, PalmWay, Keep, Pole, Home) = (plan.At, plan.Out, plan.Fingers, plan.Bends, plan.Thick, plan.Along, plan.Wrist, plan.HandWay, plan.PalmWay, plan.Keep, plan.Pole, plan.At);
        if(known.Count > 6000) known.Clear();
        foreach(var p in spot.Real) if(Vector3.Distance(p, spot.At) < .35f) known.Add(LeanCubeOf(p));
        Edge = -1;
    }

    // (how far it goes on towards you)
    internal bool HasSurface => known.Count > 0;
    internal bool Knows(Vector3 point) => LeanKnown(known, point);
    internal void FindEdge(Vector3 rootAt) {
        var near = SafeNormal(new Vector3(rootAt.X - At.X, 0, rootAt.Z - At.Z), Vector3.UnitZ);
        Edge = 0;
        while(Edge < .7f && Knows(At + near * (Edge + .02f))) Edge += .02f;
    }

    internal void ResetTurn() => Turn = 0;
    internal void TurnWheel(float wheel, int side) => Turn = Math.Clamp(Turn - wheel * 12 * MathF.PI / 180 * (side == 0 ? 1 : -1), -2, 2);
    internal void PutElbow(float swing) => Elbow = swing;
    internal void SwingBy(float by) => Swing += by;

    // (its front's where it was: slid nearer to you, there's less of it between)
    internal bool TrackKeep(Vector3 at) {
        if(keepFor == Vector3.Zero) keepFor = At;
        var again = Vector3.Distance(at, keepFor) > .25f;
        if(again) keepFor = at;
        return again;
    }

    internal bool NeedsWay => Way == Vector3.Zero || Vector3.DistanceSquared(wayFor, Stands) > .09f;
    internal void Face(Vector3 way) => (Way, wayFor) = (way, Stands);
    internal bool MarkStood() {
        if(stood) return false;
        stood = true;
        return true;
    }

    internal void RememberHome() { if(Home == Vector3.Zero) Home = At; }
    internal void SlideBy(Vector3 by) => (At, Wrist, SlidAt) = (At + by, Wrist + by, Environment.TickCount64);
    internal void BackHome() { Wrist += Home - At; At = Home; }

    internal float EaseOnto(float dt) {
        if(!Shown) {
            // (from a little off it, onto it)
            (ShownAt, ShownOut, ShownFingers, ShownAlong, Shown) = (At + Out * .07f, Out, Fingers, Along, true);
            LeanLoose.CopyTo(shownBends, 0);
        }
        var far = Vector3.Distance(At, ShownAt);
        ShownAt = Vector3.Lerp(ShownAt, At, MathF.Min(1 - MathF.Exp(-dt * 11), 2.2f * dt / MathF.Max(far, 1e-5f)));
        var turns = 1 - MathF.Exp(-dt * 10);
        ShownOut = SafeNormal(Vector3.Lerp(ShownOut, Out, turns), Out);
        ShownFingers = SafeNormal(Vector3.Lerp(ShownFingers, Fingers, turns), Fingers);
        ShownAlong = ShownAlong == Vector3.Zero ? Along : SafeNormal(Vector3.Lerp(ShownAlong, Along, turns), Along);
        // (the fingers last, as it lands)
        var closes = 1 - MathF.Exp(-dt * (far > .05f ? 4 : 13));
        for(var i = 0; i < LeanBends; i++) shownBends[i] += (Bends[i] - shownBends[i]) * closes;
        return far;
    }

    internal RpGripped PalmHold() => new(new RpHow(RpHoldKind.Palm, 0), shape, new Vector3(LeanAlong, .15f, 0), Vector3.UnitY, Vector3.UnitX);
    internal void ShapeShown(RpHandForm form) => LeanShape(shape, form, shownBends);
    internal float[] PreviewShape(RpHandForm form) {
        if(Thick <= 0) LeanShape(shape, form, Bends);
        return shape;
    }

    internal void OutOfReach(bool far, float dt) {
        farFor = far ? farFor + dt : 0;
        if(farFor > .25f) LetGo();
    }
    internal void LetGo() => Going = true;
    internal bool FadeOut(float dt) => (goneFor += dt) > 2.3f / Falls;
    internal void Resume() => (Going, goneFor, farFor) = (false, 0, 0);
    internal void PutBack(bool fromBeside) {
        Resume();
        ForgetLift();
        if(fromBeside) Shown = false;
    }

    internal void ForgetLift() => (loose, Falls) = (null, 1.9f);
    /// <summary>How fast the arm goes down again, a second. One left across them as they turned away has the longest way, round with the body: slower.
    /// (At the pace of the others it was thrown over, 4.5 m/s.)</summary>
    internal float Falls { get; private set; } = 1.9f;

    // (off the surface first, then with them as they turn away)
    internal Vector3 Lifted(Vector3 wrist, Quaternion frame, float weight, float length, float outward) {
        if(loose == null) (loose, Falls) = ((wrist, Vector3.Transform(ShownOut, Quaternion.Inverse(frame))), 1.9f / (1 + 2 * MathF.Max(0, -wrist.X * outward)));
        return loose!.Value.At + loose.Value.Off * (.07f * SmoothStep(1 - weight) / length);
    }
}
