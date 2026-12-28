using System;
using System.Collections.Generic;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// A minion's skin: their models aren't people's, so they're read on their own - the bones and the skin as they are,
// nothing human about them.
internal sealed unsafe class CreatureSkins {
    internal sealed class CreatureCloud {
        public readonly Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)> Rest = new();
        public readonly List<string> Bones = new();
        public readonly List<(Vector3 Spot, Vector3 Normal, int[] Bones, float[] Weights)> Points = new();
        public volatile bool Done;
        public SkinDraw Draw;
        public long CheckedAt;   // (zero until the frame has checked the finished skin)
    }

    // Only the frame uses the map. The worker gets the cloud and sets Done once its points are there.
    private readonly Dictionary<nint, CreatureCloud> creatureSkins = ByAddress.Map<CreatureCloud>();
    private readonly Dictionary<nint, Body> creatureBodies = ByAddress.Map<Body>();

    /// <summary>The minion they have out (0: none).</summary>
    internal static unsafe nint CompanionOf(nint actor) =>
        actor == 0 ? 0 : (nint)((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->CompanionData.CompanionObject;

    internal static unsafe bool IsCompanion(nint actor) {
        var obj = ObjectAt(actor);   // (a leash can still be on a minion the game took away)
        return obj != null && obj->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Companion;
    }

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
    internal unsafe bool CreaturePointsNow(nint actor, CreatureCloud cloud, List<(Vector3 World, Vector3 Normal, int Index)> output, int only = -1) {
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

    internal CreatureCloud? CreatureSkin(nint actor) {
        if(!Presence.Has(actor)) { creatureSkins.Remove(actor); return null; }
        var now = Environment.TickCount64;
        if(creatureSkins.TryGetValue(actor, out var cloud)) {
            if(!cloud.Done) return null;
            // A redraw can finish before the next look at what's worn. Check the draw itself before giving the skin out.
            if(cloud.CheckedAt == 0) {
                if(!cloud.Draw.Current()) { creatureSkins.Remove(actor); return null; }
                cloud.CheckedAt = now;
                return cloud;
            }
            if(now - cloud.CheckedAt < 1000 && Outfits.Known(actor) == cloud.Draw.Look) return cloud;
        }
        if(Worn(actor) == null || Outfits.Known(actor) is not { Version.Draw: not 0 } look) return null;
        var obj = ObjectAt(actor);
        if(obj == null) return null;
        var draw = new SkinDraw(actor, Presence.Number(actor), obj->ObjectIndex, (nint)obj->DrawObject, look);
        if(cloud != null && cloud.Draw == draw) { cloud.CheckedAt = now; return cloud; }
        if(draw.Current()) RequestCreatureSkin(draw);
        return null;
    }

    /// <summary>A minion's skin read (once, in the background - again if its model changes).</summary>
    private unsafe void RequestCreatureSkin(SkinDraw draw) {
        var actor = draw.Actor;
        var cloud = new CreatureCloud { Draw = draw };
        creatureSkins[actor] = cloud;
        try {
            var pose = MinionPose(actor, out _);
            var files = ModelFiles(actor);
            if(pose == null || files.Count == 0) { cloud.Done = true; return; }
            foreach(var bone in Skeletons.Of(pose).Rest) if(bone.Name.Length > 0) cloud.Rest[bone.Name] = bone.Model;
            var reader = ModelReader;
            Background.Run("minion's skin", _ => LoadCreatureSkin(reader, cloud, files));
        } catch(Exception ex) {
            Log.Warning($"[leash] couldn't read a minion's model ({ex})");
            cloud.Done = true;
        }
    }

    private static void LoadCreatureSkin(Ape.BodyReader reader, CreatureCloud cloud, List<string> files) {
        try {
            var slots = new Dictionary<string, int>();
            var notes = new List<string>();
            var all = new List<(Vector3 Spot, Vector3 Normal, int[] Bones, float[] Weights)>();
            foreach(var file in files) {
                Ape.DecodedModel mdl;
                try {
                    if(OpenModel(reader, file) is not { } read) continue;
                    mdl = read;
                } catch(Exception ex) { notes.Add($"{System.IO.Path.GetFileName(file)}: unreadable ({ex.GetType().Name})"); continue; }
                var points = 0;
                var unknownBones = new HashSet<string>();
                foreach(var mesh in mdl.Meshes.Span) {
                    // (eyes and all: anywhere on a minion's a place for it)
                    var palette = SkinMesh.BoneNames(mdl, mesh);
                    if(palette.Length == 0 && mesh.Positions.Length > 0) { unknownBones.Add("(no bone table)"); continue; }
                    // A rigid mesh follows the first bone of its own table.
                    var rigid = mesh.Slots == 0;
                    for(var i = 0; i < mesh.Positions.Length; i++) {
                        points++;
                        var vertex = new SkinMesh.FileVertex(mesh, i);
                        var indices = vertex.Indices;
                        var weights = vertex.Weights;
                        var used = new List<int>();
                        var ws = new List<float>();
                        for(var k = 0; k < (rigid ? 1 : mesh.Slots); k++) {
                            var weight = rigid ? 1f : weights[k];
                            var index = rigid ? 0 : indices[k];
                            if(weight <= 0 || index >= palette.Length) continue;
                            var bone = palette[index];
                            if(!cloud.Rest.ContainsKey(bone)) { unknownBones.Add(bone); continue; }
                            if(!slots.TryGetValue(bone, out var slot)) { slot = slots[bone] = cloud.Bones.Count; cloud.Bones.Add(bone); }
                            used.Add(slot);
                            ws.Add(weight);
                        }
                        if(used.Count == 0) continue;
                        var total = 0f;
                        foreach(var w in ws) total += w;
                        for(var k = 0; k < ws.Count; k++) ws[k] /= total;
                        all.Add((vertex.Position, vertex.Normal, used.ToArray(), ws.ToArray()));
                    }
                }
                notes.Add($"{System.IO.Path.GetFileName(file)}: {mdl.Meshes.Length} meshes, {points} points{(unknownBones.Count > 0 ? $", bones not in its skeleton: {string.Join(" ", unknownBones)}" : string.Empty)}");
            }
            // thinned out evenly by area: one point per small cube
            var taken = new HashSet<(int, int, int)>();
            const float cube = 0.008f;
            foreach(var v in all)
                if(taken.Add(((int)MathF.Floor(v.Spot.X / cube), (int)MathF.Floor(v.Spot.Y / cube), (int)MathF.Floor(v.Spot.Z / cube))))
                    cloud.Points.Add(v);
            // (nothing of its skin readable: its bones stand in - a spot on each, so a leash still goes on anywhere along it)
            if(cloud.Points.Count == 0)
                foreach(var (name, rest) in cloud.Rest) {
                    if(name.StartsWith("n_", StringComparison.Ordinal) && name != "n_hara") continue;   // (the root / placement ones)
                    if(!slots.TryGetValue(name, out var slot)) { slot = slots[name] = cloud.Bones.Count; cloud.Bones.Add(name); }
                    cloud.Points.Add((rest.At, Vector3.UnitY, new[] { slot }, new[] { 1f }));
                }
            Log.Information($"[leash] a minion's skin: {cloud.Points.Count} points from {all.Count} ({string.Join("; ", notes)})");
        } catch(Exception ex) {
            Log.Warning($"[leash] reading a minion's skin failed ({ex})");
        } finally {
            cloud.Done = true;
        }
    }
}
