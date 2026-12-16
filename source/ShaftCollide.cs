using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A shaft in nobody bends off the bodies it meets, instead of going through them: everyone near stood in for by a few
// rounded sticks (the trunk, the upper and lower legs, the head), and the shaft's own swing (PenisSoft.cs) kept out of
// them - hard or soft, its physics on or not. Not off whoever it's in a DPS or a stroke with: that has it. Each screen
// works it out by itself.
public sealed partial class Plugin {
    private volatile nint[] collideBodies = Array.Empty<nint>();   // (who's near enough to bump into - the UI's, read by the bone update)
    private const float CollideNear = 4f;        // (m from you: looked at)
    private const float CollideReach = 0.9f;     // (m from a shaft's base: bumped into)
    private const int CollideMost = 10;

    /// <summary>(Every frame, UI) the characters near you: players, your copy, the actors posed in GPose.</summary>
    private void UpdateCollideBodies() {
        if(!config.Enabled || !config.PenisCollides || Objects.LocalPlayer is not { } self) { if(collideBodies.Length > 0) collideBodies = Array.Empty<nint>(); return; }
        var near = new List<(nint Who, float Far)>();
        foreach(var obj in Objects) {
            if(obj is not ICharacter || obj.Address == 0) continue;
            var isCopy = obj.Address == testClone;
            if(!isCopy && obj is not IPlayerCharacter && !(Client.IsGPosing && obj.ObjectIndex >= 200)) continue;
            var far = Vector3.Distance(obj.Position, self.Position);
            if(far <= CollideNear) near.Add((obj.Address, far));
        }
        near.Sort((a, b) => a.Far.CompareTo(b.Far));
        if(near.Count > CollideMost) near.RemoveRange(CollideMost, near.Count - CollideMost);
        var list = new nint[near.Count];
        for(var i = 0; i < list.Length; i++) list[i] = near[i].Who;
        var same = list.Length == collideBodies.Length;
        for(var i = 0; same && i < list.Length; i++) same = list[i] == collideBodies[i];
        if(!same) collideBodies = list;
    }

    /// <summary>Whether anyone's near enough to this one's shaft to bump into (not itself, not who it's with).</summary>
    private bool CollideAnyNear(nint actor) {
        if(!config.PenisCollides || !Root(actor, out var at, out _, out _)) return false;
        foreach(var other in collideBodies)
            if(other != actor && other != 0 && !CollideWith(actor, other) && Root(other, out var theirs, out _, out _) && Vector3.Distance(at, theirs) < 2.2f) return true;
        return false;
    }

    /// <summary>The two are at it together - a DPS, a stroke: neither's shaft is kept off the other.</summary>
    private bool CollideWith(nint actor, nint other) {
        foreach(var (from, on, _, _) in dpsNow) if((from == actor && on == other) || (from == other && on == actor)) return true;
        foreach(var (from, on, _, _) in handStrokesNow) if((from == actor && on == other) || (from == other && on == actor)) return true;
        return false;
    }

    private static readonly (string A, string B, float R)[] CollideSticks = {
        ("j_kosi", "j_sebo_b", 0.105f), ("j_sebo_b", "j_kubi", 0.115f),
        ("j_asi_a_l", "j_asi_b_l", 0.068f), ("j_asi_a_r", "j_asi_b_r", 0.068f),
        ("j_asi_b_l", "j_asi_c_l", 0.045f), ("j_asi_b_r", "j_asi_c_r", 0.045f),
        ("j_kao", "j_kao", 0.095f),
    };

    /// <summary>(The bone update, a shaft's swing) the others near it, as sticks in this one's own model space - added to
    /// what its swing keeps out of.</summary>
    private unsafe void CollideObstacles(nint actor, Vector3 rootAt, Quaternion toModel, float size, Vector3 baseAt) {
        if(!config.PenisCollides) return;
        var bodies = collideBodies;
        foreach(var other in bodies) {
            if(other == actor || other == 0 || !ObjectAlive(other) || CollideWith(actor, other)) continue;
            if(!Root(other, out var theirAt, out var theirTurn, out var theirScale)) continue;
            var theirBase = Vector3.Transform(theirAt - rootAt, toModel) / size;
            if(Vector3.Distance(theirBase, baseAt) > 2.4f / MathF.Max(size, 0.3f)) continue;
            var pose = Pose(other, out _);
            if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) continue;
            var body = HandBody(other);
            var theirSize = MathF.Max(theirScale.Y, 0.01f);
            foreach(var (a, b, r) in CollideSticks) {
                if(!Read(pose, BoneIndex(body, pose, a), out var pa, out _) || !Read(pose, BoneIndex(body, pose, b), out var pb, out _)) continue;
                if(a == b) pb = pa = pa + Vector3.UnitY * 0.07f;   // (the head: a ball above its bone)
                var wa = theirAt + Vector3.Transform(pa * theirScale, theirTurn);
                var wb = theirAt + Vector3.Transform(pb * theirScale, theirTurn);
                var ma = Vector3.Transform(wa - rootAt, toModel) / size;
                var mb = Vector3.Transform(wb - rootAt, toModel) / size;
                if(MathF.Min(Vector3.Distance(ma, baseAt), Vector3.Distance(mb, baseAt)) > CollideReach / MathF.Max(size, 0.3f) + Vector3.Distance(ma, mb)) continue;
                if(softObstacles.Count < 48) softObstacles.Add((ma, mb, r * theirSize / size));
            }
        }
    }
}
