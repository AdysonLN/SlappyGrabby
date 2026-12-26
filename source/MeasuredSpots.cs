using System;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// What goes by a measured body (MeasuredBodies): the spots left as they come, the plug, the tip.
public sealed partial class Plugin {
    /// <summary>A pussy's or butthole's spot left as it comes: its place is DpsDefault's (a pair's come rounded to 1 mm). How
    /// deep, the way in and where it heads for can be tuned and it's still left alone.</summary>
    private bool HoleLeftAlone(DpsHole hole, int which) =>
        which is 0 or 1 && Vector3.Distance(hole.At, dpsDefaults[which].At) < 0.001f && Vector3.Distance(hole.Way, dpsDefaults[which].Way) < 0.002f &&
        Vector3.Distance(hole.StartBy, dpsDefaults[which].StartBy) < 0.001f && MathF.Abs(hole.InOut - dpsDefaults[which].InOut) < 0.001f;

    /// <summary>A spot's place in its bone's own space: as set - but one left as it comes, on a measured body, where its
    /// opening is. (One that's been picked or moved, a preset, a pair's or an actor's own stays where it's put.) <paramref name="atRest"/>: on the skin as it rests, not as drawn.</summary>
    internal Vector3 HoleAt(nint actor, int which, DpsHole hole, bool atRest = false) {
        if(!config.MeasuredSpots || !HoleLeftAlone(hole, which)) return hole.At;
        // (a body being measured again - other clothes on: where it was till then)
        return MeasuredAsk(actor)?.Openings[which] is { } at ? (atRest ? at.Rest : at.Now) - at.Start : hole.At;
    }

    private bool MidLeftAlone(DpsHole hole, int which) =>
        MathF.Abs(hole.MidAlong - dpsDefaults[which].MidAlong) < 0.001f && Vector3.Distance(hole.Mid, dpsDefaults[which].Mid) < 0.001f;

    private bool InsideLeftAlone(DpsHole hole, int which) => Vector3.Distance(hole.Inside, dpsDefaults[which].Inside) < 0.001f;

    /// <summary>The way the canal runs in from a spot left as it comes, on a measured body, in the hip bone's own space - for a
    /// middle point left as it comes too. False: one set by hand, or no canal that tells.</summary>
    private bool MeasuredCanal(nint actor, int which, DpsHole hole, out Vector3 way) {
        way = default;
        if(!config.MeasuredSpots || !HoleLeftAlone(hole, which) || !MidLeftAlone(hole, which) || MeasuredAsk(actor)?.Openings[which] is not { } place) return false;
        way = place.Canal;
        return way != default;
    }

    /// <summary>How far a spot's middle point is moved off the line, and its inside point off its bone, as they are on that body
    /// now: as set, or onto its canal, into its mouth.</summary>
    internal (Vector3 Mid, Vector3 Inside) HoleInner(nint actor, int which, DpsHole hole) =>
        DpsHoleWorld(actor, which, hole, out _, out _, out _, out _, out var mid, out var inside) ? (mid, inside) : (hole.Mid, hole.Inside);

    /// <summary>How far a measured pussy is from where the fingers' shapes were made for (m, in the hip bone's space). None: not
    /// measured.</summary>
    private Vector3 MeasuredOpeningShift(nint actor, float raceScale) =>
        MeasuredOpeningAt(actor, 0, out var at) ? at - dpsDefaults[0].At * raceScale : Vector3.Zero;

    /// <summary>Where a plug sits on a measured body (world): in its butthole - where its owner put that spot, or as measured -
    /// and the way in there: along its canal, or where it has none that tells, straight in through the skin about it (none: a
    /// spot put by hand). False: not measured.</summary>
    private unsafe bool MeasuredPlug(nint actor, out Vector3 point, out Vector3 into) {
        point = into = default;
        if(!MeasuredOpeningAt(actor, 1, out _)) return false;
        var hole = DpsHoleFor(actor, 1) is { Set: true } set ? set : DpsDefault(1);
        var deep = MeasuredCanal(actor, 1, hole, out var way);
        var canal = deep;
        if(!deep && HoleLeftAlone(hole, 1) && MeasuredAsk(actor)?.Openings[1] is { } shallow && shallow.Into != default) (canal, way) = (true, shallow.Into);
        // (in the bone update: on the hip bone as it'll be drawn - Customize+ can have it moved by a cm, and the plug's not on it)
        if(OnBoneThread && HoleLeftAlone(hole, 1) && MeasuredFor(actor) is { } m && m.Openings[1] is { } place && m.Outfit!.HipOnly is { Length: 1 } hip &&
           MeasuredBones(actor, m, hip) is { } bones && Matrix4x4.Decompose(bones[m.Outfit.Hip[1]], out _, out var hipTurn, out var hipAt) &&
           Root(actor, out var rootAt, out var rootTurn, out var rootScale)) {
            measuredUsed.Add(actor);
            point = rootAt + Vector3.Transform((hipAt + Vector3.Transform(place.Now, hipTurn)) * rootScale, rootTurn);
            if(canal) into = SafeNormal(Vector3.Transform(Vector3.Transform(way, hipTurn), rootTurn), default);
            return float.IsFinite(point.X + point.Y + point.Z + into.X + into.Y + into.Z);
        }
        if(!DpsHoleWorld(actor, 1, hole, out point, out _, out var mid, out _)) return false;
        if(deep) into = SafeNormal(mid - point, default);
        else if(canal) {
            // (no canal of its own: DPS's middle point isn't on this way, so from the hip bone as it's drawn)
            var pose = Pose(actor, out _);
            if(pose != null && Read(pose, BoneIndex(HandBody(actor), pose, DpsBone(1)), out _, out var hipNow) && Root(actor, out _, out var turn, out _))
                into = SafeNormal(Vector3.Transform(Vector3.Transform(way, hipNow), turn), default);
        }
        return true;
    }

    /// <summary>How far an opening's sides stand off its way in now (m, half across, its body's size): NaN when not measured.</summary>
    private float MeasuredOpeningHalf(nint actor, int which) =>
        MeasuredOpening(actor, which, out var m) is { } opening && MeasuredBones(actor, m!, m!.Outfit!.Holes[which]) is { } bones && HoleLine(actor, which, out var from, out var into, out var big) &&
        opening.HalfWidth(bones, from, into) is > 0f and var wide ? wide * big : float.NaN;

    /// <summary>The spot and the way in there, in its body's own space - and how big that body is.</summary>
    private bool HoleLine(nint actor, int which, out Vector3 at, out Vector3 along, out float size) {
        at = along = default;
        size = 1f;
        var hole = DpsHoleFor(actor, which);
        if(hole is not { Set: true } || !DpsHoleWorld(actor, which, hole, out var spot, out var way) || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var undo = Quaternion.Inverse(rootTurn);
        size = MathF.Max(rootScale.Y, 0.01f);
        at = Vector3.Transform(spot - rootAt, undo) / size;
        along = SafeNormal(Vector3.Transform(way, undo), Vector3.UnitY);
        return true;
    }
}
