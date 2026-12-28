using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SpotPoints = (System.Numerics.Vector3? Mid, System.Numerics.Vector3? Inside);

namespace GrabbySlappy;

/// <summary>Reads and updates per-actor DPS hole settings, measured offsets, and crouch levels for GPose and IPC scenes.</summary>
internal sealed class GposeActors(DpsActors dpsActors, ActorSettings actorSettings, GposeStyles actorStyles,
    MeasuredSpots measuredSpots, HoleSpots holeSpots, Climaxes climaxes, Crouching crouching) {
    internal static Vector3 SceneMidLimit => new(0.15f, 0.15f, 0.15f);
    internal static Vector3 SceneInsideLimit => new(0.15f, 0.25f, 0.2f);

    /// <summary>One actor, or both in a pair, on the DPS tab's list.</summary>
    internal bool SceneActorsOffered(nint actor, nint other = 0) {
        var actors = dpsActors.DpsPoseActors();
        return actors.Any(a => a.Address == actor) && (other == 0 || actors.Any(a => a.Address == other));
    }

    /// <summary>An actor's settings. Its spots' middle and inside points as they are on that body: left as they come, on a
    /// measured one, they're on its canal or in its mouth, not where the numbers kept say (as the sliders have it). Which those
    /// are is told too: all of it kept and sent back later - a scene's - leaves them as they come, on whatever body it is then.</summary>
    internal (Settings Profile, SpotPoints[] Measured) SceneActorSettings(nint actor) {
        var own = actorSettings.Of(actor);
        var measured = new SpotPoints[3];
        var seen = new DpsHole[3];
        for(var i = 0; i < 3; i++) {
            var set = HoleIn(own, i);
            var hole = seen[i] = CopyHole(set);
            measured[i] = SpotMeasured(actor, i, set);
            if(measured[i].Mid is { } mid) hole.Mid = mid;
            if(measured[i].Inside is { } inside) hole.Inside = inside;
        }
        return (own.WithSpots(seen), measured);
    }

    /// <summary>A spot's middle and inside points where they're measured to be (within what can be set) - null: as set.</summary>
    private SpotPoints SpotMeasured(nint actor, int which, DpsHole hole) {
        var (mid, inside) = measuredSpots.Inner(actor, which, hole);
        return (SameSpotPoint(mid, hole.Mid) ? null : Vector3.Clamp(mid, -SceneMidLimit, SceneMidLimit), SameSpotPoint(inside, hole.Inside) ? null : Vector3.Clamp(inside, -SceneInsideLimit, SceneInsideLimit));
    }

    /// <summary>(Half a step of theirs)</summary>
    private static bool SameSpotPoint(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 0.0005f;

    /// <summary>What's sent goes from what was told: a spot's point that's moved goes from where it is on that body, and the
    /// rest of the spot stays there (as with the sliders: SpotSlider, KeepSpot); one sent back as it was told is still as it was.</summary>
    /// <param name="apply">Sets the values and gives back which points were measured when the scene was saved.</param>
    internal void SetSceneActorSettings(nint actor, Func<Settings, SpotPoints[]> apply) {
        // (none of its own yet - or yours themselves, on your own character: a copy of yours to start from)
        var own = actorSettings.Of(actor);
        if(ReferenceEquals(own, actorSettings.Yours())) own = actorSettings.StartProfile(actor);
        var before = new (DpsHole Set, Vector3 At, Vector3? Mid, Vector3? Inside)[3];
        for(var i = 0; i < 3; i++) {
            var set = CopyHole(HoleIn(own, i));
            var (mid, inside) = SpotMeasured(actor, i, set);
            before[i] = (set, measuredSpots.At(actor, i, set), mid, inside);
        }
        for(var i = 0; i < 3; i++) (HoleIn(own, i).Mid, HoleIn(own, i).Inside) = (before[i].Mid ?? before[i].Set.Mid, before[i].Inside ?? before[i].Set.Inside);
        var told = apply(own);
        for(var i = 0; i < 3; i++) {
            var hole = HoleIn(own, i);
            var (set, at, mid, inside) = before[i];
            // (its start moved: the rest kept where it was - but the mouth's, that's where the face has it)
            var moved = i != 2 && (!SameSpotPoint(hole.StartBy, set.StartBy) || MathF.Abs(hole.InOut - set.InOut) >= 0.0005f);
            if(moved) hole.At = at;
            if(told[i].Mid is { } midTold && SameSpotPoint(hole.Mid, midTold) && MathF.Abs(hole.MidAlong - dpsDefaults[i].MidAlong) < 0.0005f) hole.Mid = dpsDefaults[i].Mid;
            else if(mid is { } m && SameSpotPoint(hole.Mid, m) && MathF.Abs(hole.MidAlong - set.MidAlong) < 0.0005f && !moved) hole.Mid = set.Mid;
            if(told[i].Inside is { } insideTold && SameSpotPoint(hole.Inside, insideTold)) hole.Inside = dpsDefaults[i].Inside;
            else if(inside is { } n && SameSpotPoint(hole.Inside, n)) hole.Inside = set.Inside;
        }
        actorStyles.RebuildStyle(actorSettings, actor);
    }

    internal (bool HasPenis, float Crouch, bool CanCrouch) SceneActorState(nint actor, List<int> holes) {
        var hasPenis = climaxes.GposeActorHasPenis(actor);
        // (every spot's somewhere, as it comes: these are the ones set up on this body)
        for(var i = 0; i < 3; i++) {
            var hole = holeSpots.For(actor, i);
            if(hole.Set && (hole.At != dpsDefaults[i].At || hole.Way != dpsDefaults[i].Way)) holes.Add(i);
        }
        return (hasPenis, crouching.Level(actor), actorSettings.Yours().Enabled && !Seated(actor));
    }

    internal bool CrouchSceneActor(nint actor, float level) {
        if(actor == 0 || !float.IsFinite(level) || Seated(actor)) return false;
        level = Math.Clamp(level, 0f, Crouching.Top);
        crouching.Set(actor, level);
        return true;
    }
}
