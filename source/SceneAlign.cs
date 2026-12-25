using System;
using System.Collections.Generic;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// A scene's auto align - GPose's actors, and your own actors out of it: nobody there is moved by a heels plugin, so the
// one that can be moved (the giver; else the receiver) is put there itself - turned to face as the other does, then
// moved till the shaft's bone is on the spot's, as the line-up does it for you. Measured once on the bones as they are
// (the bone update), put there the frame after. The align nudge moves the same one from there.
public sealed partial class Plugin {
    internal sealed class ScenePlace {
        public Vector3 At;        // (where auto align - or nothing - has it: the nudge is on top of this)
        public float Rotation;
        public Vector3 Nudge;     // (cm: +X left, +Y up, +Z forward - its own)
        public float NudgeTurn;   // (degrees)
    }
    private readonly Dictionary<nint, ScenePlace> scenePlaces = ByAddress.Map<ScenePlace>();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Mover, nint Other, int Which, bool MoverGives)> sceneAlignAsked = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Mover, Vector3 By, float Turn, string? Failed)> sceneAlignDone = new();

    /// <summary>One that can be put somewhere by us: an actor of yours - in GPose, any actor there.</summary>
    private unsafe bool SceneMovable(nint actor) =>
        actor != 0 && ObjectAlive(actor) && (IsActor(actor) || (Client.IsGPosing && ((GameObjectStruct*)actor)->ObjectIndex >= 200));

    /// <summary>(A scene's DPS added) auto align on, a pussy or a butthole: asked for - the giver moved; it can't be: the receiver.</summary>
    private void SceneAlignAsk(nint giver, nint receiver, int which) {
        if(!config.AutoAlign || which is not (0 or 1) || giver == receiver) return;
        if(SceneMovable(giver)) sceneAlignAsked.Enqueue((giver, receiver, which, true));
        else if(SceneMovable(receiver)) sceneAlignAsked.Enqueue((receiver, giver, which, false));
    }

    /// <summary>(The bone update, first) what's asked for measured: how far the one moved is to turn and go.</summary>
    private unsafe void SceneAlignRender() {
        while(sceneAlignAsked.TryDequeue(out var job)) {
            if(!ObjectAlive(job.Mover) || !ObjectAlive(job.Other)) continue;
            var ok = BonesCenter(job.Mover, job.MoverGives ? LineUpShaft(job.Which) : LineUpHole(job.Which), out var from, out var myYaw) &
                     BonesCenter(job.Other, job.MoverGives ? LineUpHole(job.Which) : LineUpShaft(job.Which), out var to, out var theirYaw);
            var draw = ((GameObjectStruct*)job.Mover)->DrawObject;
            if(!ok || draw == null) { sceneAlignDone.Enqueue((job.Mover, default, 0f, "one of them has no shaft bones, or the other no bone for that spot")); continue; }
            // (a measured opening: as the line-up has it - LineUp.cs)
            if(job.MoverGives) to += LineUpHoleShift(job.Other, job.Which); else from += LineUpHoleShift(job.Mover, job.Which);
            Vector3 root = draw->Object.Position;
            var turn = AngleDelta(theirYaw, myYaw);
            var turned = root + Vector3.Transform(from - root, Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn));
            var by = to - turned;
            if(!float.IsFinite(by.X + by.Y + by.Z + turn)) continue;
            if(by.Length() > 6f) { sceneAlignDone.Enqueue((job.Mover, default, 0f, "they're too far apart")); continue; }
            sceneAlignDone.Enqueue((job.Mover, by, turn, null));
        }
    }

    /// <summary>(Every frame, UI) what's been measured: put there - its nudge started over.</summary>
    private unsafe void UpdateSceneAlign() {
        while(sceneAlignDone.TryDequeue(out var done)) {
            if(TimingIsTheirs) continue;   // (asked for just before another plugin took over: it lines them up)
            if(done.Failed != null) { Say($"[Slappy & Grabby] auto align: {done.Failed}."); continue; }
            if(!SceneMovable(done.Mover)) continue;
            var obj = (GameObjectStruct*)done.Mover;
            // (an actor of yours: its own offset off - this is where it stands now)
            if(ActorOfMine(done.Mover) is { } mine) { mine.Offset = Vector3.Zero; mine.Turn = 0f; }
            var place = new ScenePlace { At = (Vector3)obj->Position + done.By, Rotation = obj->Rotation + done.Turn };
            ByAddress.MakeRoom(scenePlaces, 64, done.Mover);
            scenePlaces[done.Mover] = place;
            ScenePlaceApply(done.Mover, place);
        }
        if(scenePlaces.Count > 0) {
            List<nint>? gone = null;
            foreach(var who in scenePlaces.Keys) if(!ObjectAlive(who) || !SceneMovable(who)) (gone ??= new()).Add(who);
            if(gone != null) foreach(var who in gone) scenePlaces.Remove(who);
        }
    }

    private unsafe void ScenePlaceApply(nint actor, ScenePlace place) {
        var obj = (GameObjectStruct*)actor;
        var at = place.At + Vector3.Transform(place.Nudge / 100f, Quaternion.CreateFromAxisAngle(Vector3.UnitY, place.Rotation));
        var rotation = place.Rotation + place.NudgeTurn * MathF.PI / 180f;
        if(!float.IsFinite(at.X + at.Y + at.Z + rotation)) return;
        obj->SetPosition(at.X, at.Y, at.Z);
        obj->SetRotation(rotation);
    }

    /// <summary>(The align nudge, GPose) whose it moves: the actor whose settings are shown - none picked: yours there.</summary>
    private nint SceneNudgeFor() => !Client.IsGPosing ? 0 : gposeEditing != 0 && SceneMovable(gposeEditing) ? gposeEditing : GposeSelfCopy()?.Address ?? 0;

    private unsafe ScenePlace? ScenePlaceOf(nint actor, bool make) {
        if(actor == 0 || !SceneMovable(actor)) return null;
        if(scenePlaces.TryGetValue(actor, out var place) || !make) return place;
        var obj = (GameObjectStruct*)actor;
        return scenePlaces[actor] = new ScenePlace { At = obj->Position, Rotation = obj->Rotation };
    }
}
