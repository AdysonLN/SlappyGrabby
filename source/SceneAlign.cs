using System;
using System.Collections.Generic;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// A scene's auto align - GPose's actors, and your own actors out of it: nobody there is moved by a heels plugin, so the
// one that can be moved (the giver; else the receiver) is put there itself - turned to face as the other does, then
// moved till the shaft's bone is on the spot's, as the line-up does it for you. Measured once on the bones as they are
// (the bone update), put there the frame after. The align nudge moves the same one from there.
/// <summary>Where the ones of a scene are put that can be moved here: lined up by their bones, and nudged from there.</summary>
/// <param name="isActor">An actor of yours. (Any thread.)</param>
/// <param name="actorOf">The actor of yours at that address. (UI.)</param>
internal sealed partial class SceneAligns(SpotShifts shifts, HoleSpots holeSpots, Oral oral, DpsBender dpsBender, Crouching crouching,
    Func<nint, bool> isActor, Func<nint, ActorOne?> actorOf, Func<nint, nint, int, bool, bool?> handFingers) {
    private sealed class Place {
        public Vector3 At;        // (where auto align - or nothing - has it: the nudge is on top of this)
        public float Rotation;
        public Vector3 Nudge;     // (cm: +X left, +Y up, +Z forward - its own)
        public float NudgeTurn;   // (degrees)
    }
    private readonly Dictionary<nint, Place> places = ByAddress.Map<Place>();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Mover, nint Other, int Which, bool MoverGives)> asked = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Mover, Vector3 By, float Turn, string? Failed)> measured = new();

    /// <summary>One that can be put somewhere by us: an actor of yours - in GPose, any actor there.</summary>
    private unsafe bool Movable(nint actor) =>
        actor != 0 && Presence.Has(actor) && (isActor(actor) || (Client.IsGPosing && ((GameObjectStruct*)actor)->ObjectIndex >= 200));

    /// <summary>(A scene's DPS added) auto align on, a pussy or a butthole: asked for - the giver moved; it can't be: the receiver.</summary>
    internal void Ask(Settings mine, nint giver, nint receiver, int which) {
        if(!mine.AutoAlign || which is not (0 or 1) || giver == receiver) return;
        if(Movable(giver)) asked.Enqueue((giver, receiver, which, true));
        else if(Movable(receiver)) asked.Enqueue((receiver, giver, which, false));
    }

    /// <summary>(The bone update, first) what's asked for measured: how far the one moved is to turn and go.</summary>
    internal unsafe void Render() {
        while(asked.TryDequeue(out var job)) {
            if(!Presence.Has(job.Mover) || !Presence.Has(job.Other)) continue;
            var ok = BonesCenter(job.Mover, job.MoverGives ? LineUpShaft(job.Which) : LineUpHole(job.Which), out var from, out var myYaw) &
                     BonesCenter(job.Other, job.MoverGives ? LineUpHole(job.Which) : LineUpShaft(job.Which), out var to, out var theirYaw);
            var draw = ((GameObjectStruct*)job.Mover)->DrawObject;
            if(!ok || draw == null) { measured.Enqueue((job.Mover, default, 0f, "one of them has no shaft bones, or the other no bone for that spot")); continue; }
            // (a measured opening: as the line-up has it - LineUp.cs)
            if(job.MoverGives) to += shifts.Hole(job.Other, job.Which); else from += shifts.Hole(job.Mover, job.Which);
            Vector3 root = draw->Object.Position;
            var turn = AngleDelta(theirYaw, myYaw);
            var turned = root + Vector3.Transform(from - root, Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn));
            var by = to - turned;
            if(!float.IsFinite(by.X + by.Y + by.Z + turn)) continue;
            if(by.Length() > 6f) { measured.Enqueue((job.Mover, default, 0f, "they're too far apart")); continue; }
            measured.Enqueue((job.Mover, by, turn, null));
        }
    }

    /// <summary>(Every frame, UI) what's been measured: put there - its nudge started over.</summary>
    /// <param name="timingIsTheirs">Another plugin plays the animations in GPose.</param>
    internal unsafe void Update(bool timingIsTheirs) {
        while(measured.TryDequeue(out var done)) {
            if(timingIsTheirs) continue;   // (asked for just before another plugin took over: it lines them up)
            if(done.Failed != null) { Say($"[Slappy & Grabby] auto align: {done.Failed}."); continue; }
            if(!Movable(done.Mover)) continue;
            var obj = (GameObjectStruct*)done.Mover;
            // (an actor of yours: its own offset off - this is where it stands now)
            if(actorOf(done.Mover) is { } mine) Actors.ClearOffset(mine);
            var place = new Place { At = (Vector3)obj->Position + done.By, Rotation = obj->Rotation + done.Turn };
            ByAddress.MakeRoom(places, 64, done.Mover);
            places[done.Mover] = place;
            Apply(done.Mover, place);
        }
        if(places.Count > 0) {
            List<nint>? gone = null;
            foreach(var who in places.Keys) if(!Movable(who)) (gone ??= new()).Add(who);
            if(gone != null) foreach(var who in gone) places.Remove(who);
        }
    }

    private static unsafe void Apply(nint actor, Place place) {
        var obj = (GameObjectStruct*)actor;
        var at = place.At + Vector3.Transform(place.Nudge / 100f, Quaternion.CreateFromAxisAngle(Vector3.UnitY, place.Rotation));
        var rotation = place.Rotation + place.NudgeTurn * MathF.PI / 180f;
        if(!float.IsFinite(at.X + at.Y + at.Z + rotation)) return;
        obj->SetPosition(at.X, at.Y, at.Z);
        obj->SetRotation(rotation);
    }

    /// <summary>(The align nudge, GPose) whose it moves: the actor whose settings are shown - none picked: yours there.</summary>
    internal nint NudgeFor(nint shown, nint yours) => !Client.IsGPosing ? 0 : shown != 0 && Movable(shown) ? shown : yours;

    internal (Vector3 By, float Turn) NudgeOf(nint actor) => PlaceOf(actor, false) is { } place ? (place.Nudge, place.NudgeTurn) : default;

    /// <summary>Nudged by this from where they're put - or, not put anywhere, from where they stand.</summary>
    internal void Nudge(nint actor, Vector3 by, float turn) {
        if(PlaceOf(actor, true) is not { } place) return;
        (place.Nudge, place.NudgeTurn) = (by, turn);
        Apply(actor, place);
    }

    private unsafe Place? PlaceOf(nint actor, bool make) {
        if(!Movable(actor)) return null;
        if(places.TryGetValue(actor, out var place) || !make) return place;
        var obj = (GameObjectStruct*)actor;
        return places[actor] = new Place { At = obj->Position, Rotation = obj->Rotation };
    }
}
