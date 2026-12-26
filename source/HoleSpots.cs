using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>DPS: where somebody's spot is, as they're posed now, and the way in. It only answers.</summary>
internal sealed class HoleSpots(Dictionary<string, RemotePlayer> remotes, MeasuredSpots measuredSpots, OpenMouths openMouths, HoleSpots.Others others) {
    /// <summary>What it asks: whose a spot is, and how their breasts are.</summary>
    /// <param name="Own">One of an actor's with settings of its own. Null: it has none.</param>
    /// <param name="AsYours">An actor of yours, or your copy.</param>
    /// <param name="Depth">How much deeper in between the breasts their owner set it, m.</param>
    internal sealed record Others(Func<nint, int, DpsHole?> Own, Func<nint, bool> AsYours, Func<int, DpsHole> Yours, Func<nint, string> Name, Cleavage Cleavage, Func<nint, float> Depth);
    internal unsafe delegate bool Cleavage(nint actor, Body body, hkaPose* pose, Vector3 chestAt, Quaternion chestTurn, out Vector3 at);

    internal static readonly DpsHole DpsHandSpot = new() { Set = true };

    internal static string DpsBone(int which) => which == 2 ? "j_kao" : which == DpsLink.Tits ? "j_sebo_c" : "j_kosi";
    /// <summary>The bone inside the body a spot's way in heads for: the mid spine's (as the animations' rigs have the
    /// shaft's end follow), the neck's for the mouth.</summary>
    internal static string DpsInside(int which) => which == 2 ? "j_kubi" : which == DpsLink.Tits ? string.Empty : "j_sebo_b";   // (the breasts: none - straight up the cleavage)

    /// <summary>A spot as it comes (set up on one body - near enough on most; clicked / tuned on your own where not).</summary>
    internal static DpsHole DpsDefault(int which) => which switch {
        0 => new DpsHole { Set = true, At = new(0.18637f, -0.0107f, 0.00021f), Way = new(-0.99694f, 0.03958f, -0.06738f), StartBy = new(0f, 0f, -0.025f), MidAlong = 0.13f, Mid = new(0f, 0f, -0.006f) },
        1 => new DpsHole { Set = true, At = new(0.1739f, 0.04225f, -0.00756f), Way = new(-0.63795f, -0.18798f, -0.74678f), StartBy = new(0.007f, 0f, -0.005f), MidAlong = 0.13f, Mid = new(0f, 0f, 0.012f) },
        _ => new DpsHole { Set = true, At = new(0.06193f, 0.01775f, 0.00254f), Way = new(-0.13414f, -0.97653f, -0.16851f), InOut = 0f,
            StartBy = new(0f, -0.014f, 0f), Inside = new(0.008f, 0.164f, 0.060f), MidAlong = 0.05f, Mid = new(0f, 0.023f, -0.052f) },
    };

    internal static readonly DpsHole[] dpsDefaults = { DpsDefault(0), DpsDefault(1), DpsDefault(2) };

    /// <summary>Whose spot that is: yours on your own character (and its GPose copy), a pair's as they've set theirs up,
    /// anyone else's as it comes.</summary>
    internal DpsHole For(nint actor, int which) {
        if(which is DpsLink.LeftHand or DpsLink.RightHand) return DpsHandSpot;
        if(which == DpsLink.Tits) return DpsTitsSpot;
        // (GPose: an actor with settings of its own - its own spots)
        if(others.Own(actor, which) is { } own) return own;
        if(others.AsYours(actor)) return others.Yours(which);   // (an actor of yours, your copy, with none of its own: as yours)
        var name = others.Name(actor);
        if(Objects.LocalPlayer is { } self && (actor == self.Address || name == self.Name.TextValue)) return others.Yours(which);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.Dps.Holes[which] is { Set: true } theirs && others.Name(remote.Owner) == name) return theirs;
        return dpsDefaults[which];
    }

    /// <summary>A spot on someone as posed now: where it is and the way in (world).</summary>
    internal bool World(nint actor, int which, DpsHole hole, out Vector3 at, out Vector3 way) =>
        World(actor, which, hole, out at, out way, out _, out _);

    // (where the way in heads for, against the spine bone: a little under and in front of it - as the animations' rigs
    // have the shaft's end; the mouth: the neck bone itself)
    internal static Vector3 DpsInsideAt(int which) => which == 2 ? Vector3.Zero : new Vector3(0f, -0.035f, 0.04f);

    /// <summary>...and the two points it goes by after the spot (world): the one between, and the one inside (as far
    /// in as it goes).</summary>
    internal bool World(nint actor, int which, DpsHole hole, out Vector3 at, out Vector3 way, out Vector3 midAt, out Vector3 insideAt) =>
        World(actor, which, hole, out at, out way, out midAt, out insideAt, out _, out _);

    /// <summary>...and how far the one between is moved off the line, the one inside off its bone (as DpsHole's Mid, Inside).</summary>
    internal unsafe bool World(nint actor, int which, DpsHole hole, out Vector3 at, out Vector3 way, out Vector3 midAt, out Vector3 insideAt, out Vector3 midBy, out Vector3 insideBy) {
        at = way = midAt = insideAt = default;
        (midBy, insideBy) = (hole.Mid, hole.Inside);
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        if(!Read(pose, BoneIndex(HandBody(actor), pose, DpsBone(which)), out var boneAt, out var boneTurn)) return false;
        // (a pussy's / butthole's left as it comes, on a measured body, was measured against the hips as they're drawn: in the
        // bone update on them as they'll be drawn - Customize+ can have them moved by a cm, and this pose hasn't that yet)
        if(which is 0 or 1 && MeasuredSpots.LeftAlone(hole, which) && MeasuredOpeningAt(actor, which, out _) && MeasuredHip(actor, out var hipAt, out var hipTurn)) (boneAt, boneTurn) = (hipAt, hipTurn);
        const float deg = MathF.PI / 180;
        var body = HandBody(actor);
        // (a pussy's / butthole's left as it comes, on a measured body: its own opening - MeasuredSpots.cs)
        var spot = boneAt + Vector3.Transform(measuredSpots.At(actor, which, hole), boneTurn);
        // (the breasts: their cleavage as they are now - its bottom, where the shaft comes in under them; Tits.cs)
        if(which == DpsLink.Tits) {
            if(others.Cleavage(actor, body, pose, boneAt, boneTurn, out var cleavage)) spot = cleavage;
            // (deeper in between them, or further out, as its owner set it: along the chest's own front)
            // (several on the one shaft: as the first of them set it, for all)
            var sunk = others.Depth(actor);
            if(sunk != 0f) {
                var up = SafeNormal(Vector3.Transform(hole.Way, boneTurn), Vector3.UnitY);
                var front = spot - boneAt;
                front -= up * Vector3.Dot(front, up);
                if(front.LengthSquared() > 1e-6f) spot -= Vector3.Normalize(front) * sunk;
            }
        }
        // (the mouth: the middle of it, as it opens round the shaft - found from its lips, wherever they are on this face)
        // (...on a measured face: of its lips as they're drawn - all but the start itself by where they are shut, so that the
        // mouth opening doesn't move the rest - MeasuredParts.cs)
        var mouth = which == 2 ? MeasuredMouth(actor) : null;
        var startBy = hole.StartBy;
        if(mouth != null) {
            spot = boneAt + Vector3.Transform(mouth.Rest * mouth.Size, boneTurn);
            startBy -= dpsDefaults[2].StartBy;
        } else if(which == 2 && openMouths.Middle(actor, out var mouthMiddle) && Vector3.Distance(mouthMiddle, boneAt) < 0.3f) spot = mouthMiddle;
        // the way in: from the spot toward the middle of the body - a spine bone inside it (the belly's; the mouth: the
        // neck's), so the tip heads up inside along the spine instead of straight through. (No such bone: as clicked.)
        var modelWay = SafeNormal(Vector3.Transform(hole.Way, boneTurn), Vector3.UnitZ);
        // (everything set "left / up / forward" is in the BODY's own directions there - turned as its bones are turned
        // from how they rest: lying down, bent over, on all fours, "up" is still toward the head)
        var anchor = BoneIndex(body, pose, DpsBone(which));
        var lean = ReferenceModelTurn(pose, anchor, out var anchorRest) ? Quaternion.Normalize(boneTurn * Quaternion.Inverse(anchorRest)) : Quaternion.Identity;
        if(!float.IsFinite(lean.W)) lean = Quaternion.Identity;
        // (the start nudged as set: left / right, up / down, forward / back - in the body's own directions)
        if(startBy.LengthSquared() > 1e-10f) spot += Vector3.Transform(startBy, lean);
        var insideBone = BoneIndex(body, pose, DpsInside(which));
        var hasInside = Read(pose, insideBone, out var inside, out var insideTurn);
        var insideFrom = inside;
        var outWay = modelWay;
        if(hasInside) {
            var insideLean = ReferenceModelTurn(pose, insideBone, out var insideRest) ? Quaternion.Normalize(insideTurn * Quaternion.Inverse(insideRest)) : lean;
            if(!float.IsFinite(insideLean.W)) insideLean = lean;
            // (what comes out of a measured mouth comes out as ever, wherever its inside point is)
            outWay = SafeNormal(inside + Vector3.Transform(DpsInsideAt(which) + dpsDefaults[Math.Min(which, 2)].Inside, insideLean) - spot, modelWay);
            inside += Vector3.Transform(DpsInsideAt(which) + hole.Inside, insideLean);
            if(Vector3.Distance(inside, spot) > 0.03f) modelWay = SafeNormal(inside - spot, modelWay);
        }
        // (tipped up / down, turned left / right - in the body's own axes)
        var tipped = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -hole.Tilt * deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, hole.Turn * deg);
        modelWay = SafeNormal(Vector3.Transform(Vector3.Transform(Vector3.Transform(modelWay, Quaternion.Inverse(lean)), tipped), lean), modelWay);
        // (a measured mouth's inside point left as it comes: down the throat, at the neck's bone)
        if(mouth != null && hasInside && MeasuredSpots.InsideLeftAlone(hole, which)) {
            (inside, insideBy) = (insideFrom, Vector3.Zero);
            modelWay = SafeNormal(inside - spot, modelWay);
        }
        var model = spot + modelWay * (hole.InOut / MathF.Max(rootScale.Y, 0.01f));
        var start = mouth != null ? model + Vector3.Transform(mouth.Now - mouth.Rest * mouth.Size, boneTurn) : model;
        at = rootAt + Vector3.Transform(start * rootScale, rootTurn);
        // (the inside point as the tilt / turn leave it: as deep as it was, along the way in - and the point between:
        // part of the way there, moved off the line as set)
        var deep = hasInside ? MathF.Max(Vector3.Distance(inside, spot), 0.03f) : which == DpsLink.Tits ? 0.35f : 0.12f;
        var modelInside = model + modelWay * deep;
        var toMid = modelWay * (deep * Math.Clamp(hole.MidAlong, 0.05f, 0.95f));
        // (left as it comes, on a body with a canal of its own: as far in as ever, but along that - MeasuredSpots.cs)
        if(measuredSpots.Canal(actor, which, hole, out var canal))
            midBy = Vector3.Transform(Vector3.Transform(canal, boneTurn) * (toMid + Vector3.Transform(hole.Mid, lean)).Length() - toMid, Quaternion.Inverse(lean));
        // (a measured mouth: at the back of it)
        if(mouth != null && MeasuredSpots.MidLeftAlone(hole, which))
            midBy = Vector3.Transform(boneAt + Vector3.Transform(mouth.Back * mouth.Size, boneTurn) - model - toMid, Quaternion.Inverse(lean));
        var modelMid = model + toMid + Vector3.Transform(midBy, lean);
        insideAt = rootAt + Vector3.Transform(modelInside * rootScale, rootTurn);
        midAt = rootAt + Vector3.Transform(modelMid * rootScale, rootTurn);
        way = SafeNormal(Vector3.Transform(mouth != null ? outWay : modelWay, rootTurn), Vector3.UnitZ);
        return float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z);
    }
}
