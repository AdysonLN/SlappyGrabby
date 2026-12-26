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

    private const float TipOut = 0.002f;   // (m: the cum and the drip start this far out of a measured tip)

    /// <summary>The very end of its shaft as measured, now (world) - for one whose tip nobody set up (TipLeftAlone): the cum and
    /// the drip start right out of it then, without the way off it that was made for the usual one. False: not measured, set up
    /// by hand, another shaft than the one measured, or in a cage.</summary>
    private unsafe bool MeasuredTip(nint actor, TipSettings? tips, out Vector3 at) {
        at = default;
        if(!config.MeasuredSpots) return false;
        var mode = PenisModeOf(actor);
        if(mode == PenisNone || !TipLeftAlone(tips, mode == PenisFlaccid) || CageOf(actor) != null ||
           MeasuredAsk(actor)?.Rests is not { Tip: { } tip } rests || rests.TipSoft != (mode == PenisFlaccid)) return false;
        // (as ClickedTipWorld - but only looked at: this is asked from the UI too, in sync or not)
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale) || !PeekModel(pose, BoneIndex(HandBody(actor), pose, TipBone(mode)), out var bone)) return false;
        var turn = new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W);
        at = rootAt + Vector3.Transform((ToVector(bone.Translation) + Vector3.Transform(tip * ToVector(bone.Scale), turn)) * rootScale, rootTurn);
        if(OnBoneThread && tipFixes.TryGetValue(actor, out var fix)) at += Vector3.Transform(fix.Delta * rootScale, rootTurn);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>(UI) What the tip's settings would have to be for a measured tip that's left alone to stay where it's shown: the
    /// clicked tip, and how far off it the drip and the cum start (cm: along, up, to the side). Null: as set.</summary>
    internal (Vector3 Tip, Vector3 Drip, Vector3 Cum)? MeasuredTipAsSet(nint actor, Settings of) {
        if(actor == 0 || !MeasuredTip(actor, TipSettingsFrom(of), out var tip) || MeasuredAsk(actor)?.Rests?.Tip is not { } local) return null;
        var right = new Vector3(TipOut * 100f, 0f, 0f);
        if(PenisModeOf(actor) == PenisFlaccid) return (local, right, right);
        // (the erect one's cum starts from its last joint, not from the clicked tip: PenisTipWorld)
        if(!PenisTipWorld(actor, false, out var end, out var way, bare: true) || !ShaftEndDrawn(actor, out _, out var length) || !Root(actor, out _, out var rootTurn, out _)) return null;
        var up = Vector3.Transform(Vector3.UnitY, rootTurn);
        up = SafeNormal(up - way * Vector3.Dot(up, way), Vector3.UnitY);
        var off = (tip + way * TipOut - (end + way * (length * 0.1f))) * 100f;
        return (local, right, new(Vector3.Dot(off, way), Vector3.Dot(off, up), Vector3.Dot(off, Vector3.Cross(way, up))));
    }

    /// <summary>How far its shaft's skin goes on past the last joint as measured, as a share of its joints' length - for the shaft on
    /// those joints (0 the erect one's, 1 the flaccid one's). Null: not measured, the other one was, or in a cage.</summary>
    private float? MeasuredTipPast(nint actor, int chain) =>
        MeasuredAsk(actor)?.Rests is { TipPast: { } past } rests && rests.TipSoft == (chain == 1) && CageOf(actor) == null ? past : null;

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

    /// <summary>Held or carried by you, or on a leash of yours (GPose: on any there).</summary>
    private MeasuredTie MeasuredTied(nint actor) {
        if(press?.Target.Actor == actor || hands[0]?.Actor == actor || hands[1]?.Actor == actor || CarryOf(actor) != null) return MeasuredTie.Held;
        foreach(var (_, line) in poseLeashesNow) if(line.Actor == actor) return MeasuredTie.Leashed;
        return LeashLineOf(actor) != null ? MeasuredTie.Leashed : MeasuredTie.None;
    }

    /// <summary>(UI) whoever a shot in the air could land on, and everyone in a DPS with you (before the first one).</summary>
    private nint[] MeasuredShotAt() {
        var shot = shotPeople;
        if(shot.Length == 0 && scene.Dps.Count == 0) return [];
        var group = DpsSpeedGroup();
        if(group.Count > 0) group.Add(SelfActor()?.Address ?? 0);
        return shot.Concat(group).Distinct().Where(a => a != 0 && ObjectAlive(a)).ToArray();
    }
}
