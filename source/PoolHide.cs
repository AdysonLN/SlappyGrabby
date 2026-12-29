using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace GrabbySlappy;

// In the way at a pool table, while you play at it: you yourself, looked along the cue (the camera's where your head is); anyone who stands right before it
// then; whoever isn't in the game and walks into the table. Not seen, on your screen only and for as long as that. Nothing's redrawn and nobody's asked: each
// frame, last of all, they're put far under the floor for the drawing, and back where they were before anything looks at them again.
/// <summary>Whoever's in the way of your shot, out of the picture for as long as that takes.</summary>
internal sealed class PoolHide(GameParts parts, GameHub games) : Game(parts, games) {
    internal const float PoolFarDown = 40;                          // (metres)
    internal const float PoolInIt = .04f, PoolOutAgain = .28f;    // (how near the table's side somebody's in it; ...is out of it)
    internal const float PoolCamNear = .55f, PoolCamFree = .75f;  // (the same, to the camera)
    internal readonly record struct PoolLow(float Object, float Bones, float ObjectPut, float BonesPut);
    private volatile nint[] poolHidden = Array.Empty<nint>();
    internal Dictionary<nint, PoolLow> poolLow { get; } = new();  // (by model)
    internal List<(nint Who, nint Model)> poolLowered { get; } = new(); private readonly List<nint> poolHung = new();

    /// <summary>Whether somebody's not to be seen. off: how far from the table's side, along the floor (below 0: in it); camera: ...from the camera; was: hidden already.</summary>
    internal static bool PoolHidesThem(bool me, bool plays, bool cue, bool hides, float off, float high, float camera, bool was) =>
        me ? cue : cue && camera < (was ? PoolCamFree : PoolCamNear) || hides && !plays && MathF.Abs(high) < 1.6f && off < (was ? PoolOutAgain : PoolInIt);

    /// <summary>(The UI, every frame.)</summary>
    internal void PoolHides() {
        if(Games.Pool.poolMine.Length == 0 || Client.IsGPosing || !config.Enabled || Games.Pool.PoolItem(Games.Pool.poolMine) is not { } on || SelfActor() is not { } me) { if(poolHidden.Length > 0) poolHidden = Array.Empty<nint>(); return; }
        var cue = Games.Pool.Camera.poolEye == PoolAim.PoolEye.Cue && Games.Pool.Camera.poolCam.Held; var had = poolHidden; var mine = Array.IndexOf(had, me.Address) >= 0;
        // (you at once; the others looked for now and then)
        if(cue == mine && renderFrame % 4 != 0) return;
        var now = new List<nint>(); if(cue) now.Add(me.Address); var sees = CameraPosition(out var camera);
        for(var i = 0; i < 200; i++) {
            if(Objects[i] is not { } o || o.Address == me.Address || o.ObjectKind is not (ObjectKind.Pc or ObjectKind.Companion)) continue;
            var at = o.Position; var far = sees && camera.Y > at.Y - .3f && camera.Y < at.Y + 2.6f ? Vector2.Distance(new(camera.X, camera.Z), new(at.X, at.Z)) : 99;
            // (yours: your minion's in the way as you are)
            if(PoolHidesThem(false, Games.Pool.Bodies.poolActs.ContainsKey(o.Address), cue, config.RpPoolHides, PoolTables.PoolOff(on.P, at), at.Y - on.P.PutAt.Y, far, Array.IndexOf(had, o.Address) >= 0)) now.Add(o.Address);
        }
        poolHidden = now.ToArray();
    }

    /// <summary>(The bone update) what they hold isn't seen either: not put anywhere this frame.</summary>
    internal void PoolHidesHeld() {
        var hidden = poolHidden; if(hidden.Length == 0) return;
        foreach(var item in props.All) if(!item.P.Placed && Array.IndexOf(hidden, (nint)item.P.Owner) >= 0) LooseModels.LooseHides(its.Models.ModelOf((nint)item.P.Owner, item.Slot));
    }

    /// <summary>(The bone update, last of all) down with them.</summary>
    internal unsafe void PoolLowers() {
        if(!config.Enabled || poolHidden.Length == 0) return;
        lock(poolLow) foreach(var who in poolHidden) {
            if(!ObjectAlive(who) || Pose(who, out _) == null) continue;
            WeaponFollow.WeaponsOf(who, poolHung); poolHung.Add((nint)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject);
            foreach(var model in poolHung) if(!poolLow.ContainsKey(model) && PoolLowered((CharacterBase*)model) is { } low) { poolLow[model] = low; poolLowered.Add((who, model)); }
        }
    }
    /// <summary>(Before anything looks at them: the drawing, the next bone update) where they were. One that's gone, or been put somewhere since: left alone.</summary>
    internal unsafe void PoolRaises() {
        Games.Races.Riders.RaceGrows();
        lock(poolLow) {
        if(poolLow.Count == 0) return;
        nint had = 0; var there = false;
        foreach(var (who, model) in poolLowered) {
            if(who != had) { (had, there) = (who, ObjectAlive(who)); if(there) { WeaponFollow.WeaponsOf(who, poolHung); poolHung.Add((nint)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject); } }
            if(there && model != 0 && poolHung.Contains(model)) PoolRaised((CharacterBase*)model, poolLow[model]);
        }
        poolLow.Clear(); poolLowered.Clear();
        }
    }

    internal static unsafe PoolLow? PoolLowered(CharacterBase* model) {
        if(model == null || model->Skeleton == null) return null;
        ref var at = ref model->DrawObject.Object.Position; ref var bones = ref model->Skeleton->Transform.Position; float a = at.Y, b = bones.Y;
        if(!float.IsFinite(a + b)) return null;
        at.Y = a - PoolFarDown; bones.Y = b - PoolFarDown; return new(a, b, at.Y, bones.Y);
    }
    internal static unsafe void PoolRaised(CharacterBase* model, in PoolLow low) {
        if(model == null || model->Skeleton == null) return;
        if(model->DrawObject.Object.Position.Y == low.ObjectPut) model->DrawObject.Object.Position.Y = low.Object;
        if(model->Skeleton->Transform.Position.Y == low.BonesPut) model->Skeleton->Transform.Position.Y = low.Bones;
    }
}
