using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// Leashing minions: a chain / thin chain / leather / retractable leash put on anywhere on a minion's body - as the nipple
// chain's clamps: Ctrl over a minion in reach while carrying one of those, a dot on its skin under the mouse; click, it's
// clipped on there (hold and drag on it after to move it). The spot is a point of the minion's own model, so it moves
// with whatever bone moves that part of it. The minion isn't walked about - it goes where it goes (yours follows you).
// (Their models aren't people's: read here on their own - the bones and the skin as they are, nothing human about them.)
public sealed partial class Plugin {

    private readonly Dictionary<nint, Body> creatureBodies = ByAddress.Map<Body>();
    private readonly Dictionary<(nint Actor, Vector3 Spot), (CreatureCloud Cloud, int Point)> creatureSpotCache = ByAddress.Map<(nint Actor, Vector3 Spot), (CreatureCloud Cloud, int Point)>(k => k.Actor);
    private (nint Actor, Vector3 Spot)? minionPicked;   // (carrying a leash: the spot picked on the minion it's being clipped on)
    private LeashLine? minionDragging;
    private bool minionMouseWas;

    internal static unsafe bool IsCompanion(nint actor) =>
        actor != 0 && ((GameObjectStruct*)actor)->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Companion;

    /// <summary>This minion is yours (out with you).</summary>
    internal static unsafe bool MyMinion(nint self, nint minion) {
        var me = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)self;
        var it = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)minion;
        var id = ((GameObjectStruct*)self)->EntityId;
        return (nint)me->CompanionData.CompanionObject == minion || it->CompanionOwnerId == id || ((GameObjectStruct*)minion)->OwnerId == id;
    }

    private Body CreatureBody(nint actor) {
        if(!creatureBodies.TryGetValue(actor, out var body)) {
            ByAddress.MakeRoom(creatureBodies, 32, actor);
            creatureBodies[actor] = body = new Body { Actor = actor };
        }
        return body;
    }

    /// <summary>A minion's skin now (world), every point - or only <paramref name="only"/>.</summary>
    private unsafe bool CreaturePointsNow(nint actor, CreatureCloud cloud, List<(Vector3 World, Vector3 Normal, int Index)> output, int only = -1) {
        output.Clear();
        var pose = MinionPose(actor, out var skeleton);
        if(pose == null || skeleton == null || !cloud.Done) return false;
        var rootAt = (Vector3)skeleton->Transform.Position;
        var rootTurn = skeleton->Transform.Rotation;
        var rootScale = (Vector3)skeleton->Transform.Scale;
        var body = CreatureBody(actor);
        var count = cloud.Bones.Count;
        var ok = new bool[count];
        var spin = new Quaternion[count];
        var curAt = new Vector3[count];
        var curTurn = new Quaternion[count];
        var restAt = new Vector3[count];
        var restUndo = new Quaternion[count];
        var grow = new Vector3[count];
        for(var b = 0; b < count; b++) {
            var name = cloud.Bones[b];
            var index = BoneIndex(body, pose, name);
            if(index < 0 || !cloud.Rest.TryGetValue(name, out var rest) || !PeekModel(pose, index, out var t)) continue;
            ok[b] = true;
            curAt[b] = ToVector(t.Translation);
            curTurn[b] = new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
            var scale = ToVector(t.Scale);
            grow[b] = new Vector3(scale.X / MathF.Max(rest.Scale.X, 1e-4f), scale.Y / MathF.Max(rest.Scale.Y, 1e-4f), scale.Z / MathF.Max(rest.Scale.Z, 1e-4f));
            restAt[b] = rest.At;
            restUndo[b] = Quaternion.Inverse(rest.Turn);
            spin[b] = Quaternion.Normalize(curTurn[b] * restUndo[b]);
        }
        void One(int i) {
            var (restPos, normal, bones, weights) = cloud.Points[i];
            Vector3 sum = Vector3.Zero, facing = Vector3.Zero;
            var total = 0f;
            for(var k = 0; k < bones.Length; k++) {
                var b = bones[k];
                if(!ok[b]) continue;
                var local = Vector3.Transform(restPos - restAt[b], restUndo[b]);
                sum += (curAt[b] + Vector3.Transform(local * grow[b], curTurn[b])) * weights[k];
                facing += Vector3.Transform(normal, spin[b]) * weights[k];
                total += weights[k];
            }
            if(total <= 0.01f) return;
            var model = sum / total;
            output.Add((rootAt + Vector3.Transform(model * rootScale, rootTurn), SafeNormal(Vector3.Transform(facing, rootTurn), Vector3.UnitY), i));
        }
        if(only >= 0) { if(only < cloud.Points.Count) One(only); }
        else for(var i = 0; i < cloud.Points.Count; i++) One(i);
        return output.Count > 0;
    }

    private readonly List<(Vector3 World, Vector3 Normal, int Index)> creatureScratch = new();

    /// <summary>A leash's spot on a minion (world, a hair out of its skin) and the way out there.</summary>
    private bool MinionSpotNow(nint actor, Vector3 spot, out Vector3 point, out Vector3 outWay, LeashTune? tuned = null) {
        point = outWay = default;
        RequestCreatureSkin(actor);
        if(!creatureSkins.TryGetValue(actor, out var cloud) || !cloud.Done || cloud.Points.Count == 0) return false;
        if(!creatureSpotCache.TryGetValue((actor, spot), out var known) || known.Cloud != cloud) {
            var best = -1;
            var bestDistance = float.MaxValue;
            for(var i = 0; i < cloud.Points.Count; i++) {
                var d = Vector3.DistanceSquared(cloud.Points[i].Spot, spot);
                if(d < bestDistance) { bestDistance = d; best = i; }
            }
            if(creatureSpotCache.Count > 64) creatureSpotCache.Clear();
            creatureSpotCache[(actor, spot)] = known = (cloud, best);
        }
        if(known.Point < 0 || !CreaturePointsNow(actor, cloud, creatureScratch, known.Point)) return false;
        var (world, normal, _) = creatureScratch[0];
        point = world + normal * (tuned ?? MyTune).MinionOut;
        outWay = normal;
        return float.IsFinite(point.X);
    }

    /// <summary>Ctrl over a minion: carrying a chain / leather / retractable leash - one in reach, the dot where it'd
    /// go, a click clips it on there; one already on your leash - click / drag to move it. True: the mouse is this's.</summary>
    private unsafe bool UpdateMinionSpot() {
        var down = GameInFront() && (GetAsyncKeyState(0x01) & 0x8000) != 0;   // (a click in another window isn't one here)
        var pressed = down && !minionMouseWas;
        minionMouseWas = down;
        var lines = new List<LeashLine>();
        foreach(var line in leashLines) if(IsCompanion(line.Actor) && ObjectAlive(line.Actor)) lines.Add(line);
        var carried = leashCarry && ThroatType(TypePart(leashCarrySkin)) && (leashReachTo == 0 || leashReachClipped);
        var io = ImGui.GetIO();
        var ctrl = io.KeyCtrl || (GetAsyncKeyState(0x11) & 0x8000) != 0;
        if(minionDragging != null && (!down || !ctrl || !lines.Contains(minionDragging))) {
            if(lines.Contains(minionDragging) && minionDragging.MinionRest is { } placed && MinionSpotNow(minionDragging.Actor, placed, out var at, out _))
                PlaySound("clip_click", at, 0.6f, 0.75f);
            minionDragging = null;
            return down;
        }
        if((lines.Count == 0 && !carried) || !ctrl || typingNow || Client.IsGPosing || Objects.LocalPlayer is not { } self) return false;
        if(io.WantCaptureMouse && !grabOverlayUp) return false;
        if(!CameraPosition(out var camera)) return false;
        var mouse = ImGui.GetMousePos();
        var who = new List<(nint Actor, LeashLine? Line)>();
        foreach(var line in lines) who.Add((line.Actor, line));
        if(carried && minionDragging == null)
            foreach(var obj in Objects) {
                if(!IsCompanion(obj.Address) || !MyMinion(self.Address, obj.Address) || LeashLineOf(obj.Address) != null) continue;   // (only your own minion)
                if(Horizontal(obj.Position - self.Position).Length() > config.LeashReach + 0.5f) continue;
                who.Add((obj.Address, null));
            }
        var wide = 30 * UiScale;
        (nint Actor, LeashLine? Line, CreatureCloud Cloud, int Index, Vector3 World)? pick = null;
        var nearest = float.MaxValue;
        var candidates = new List<(nint Actor, LeashLine? Line, CreatureCloud Cloud, int Index, Vector3 World, float Depth, float Distance)>();
        foreach(var (actor, line) in who) {
            RequestCreatureSkin(actor);
            if(!creatureSkins.TryGetValue(actor, out var cloud) || !cloud.Done || !CreaturePointsNow(actor, cloud, creatureScratch)) continue;
            foreach(var (world, _, index) in creatureScratch) {
                if(!GameGui.WorldToScreen(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide) continue;
                var depth = Vector3.Distance(camera, world);
                nearest = MathF.Min(nearest, depth);
                candidates.Add((actor, line, cloud, index, world, depth, distance));
            }
        }
        var best = float.MaxValue;
        foreach(var c in candidates)
            if(c.Depth <= nearest + 0.03f && c.Distance < best) { best = c.Distance; pick = (c.Actor, c.Line, c.Cloud, c.Index, c.World); }
        if(minionDragging != null && pick is { } other && other.Line != minionDragging) pick = null;
        if(pick is not { } hit) return minionDragging != null;
        var spot = hit.Cloud.Points[hit.Index].Spot;
        if(hit.Line != null) {
            if(pressed) minionDragging = hit.Line;
            if(minionDragging == hit.Line) hit.Line.MinionRest = spot;
        } else if(pressed) {
            minionPicked = (hit.Actor, spot);
            StartLeashReach(hit.Actor);
            if(leashReachTo != hit.Actor) minionPicked = null;
            return true;
        }
        if(GameGui.WorldToScreen(hit.World, out var dot)) {
            var draw = ImGui.GetForegroundDrawList();
            var r = 4.5f * UiScale;
            draw.AddCircleFilled(dot, r, 0xE0FFFFFF);
            draw.AddCircle(dot, r, 0xC0000000, 16, 1.5f);
        }
        return pressed || minionDragging != null;
    }
}
