using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal readonly record struct BaseHandFile(string GamePath, string File, ushort Race);

    private RaceDeformer? EnsureRaceDeformer() {
        if(Volatile.Read(ref raceDeformer) is { } cached) return cached;
        try {
            var bytes = Data.GetFile("chara/xls/boneDeformer/human.pbd")?.Data;
            if(bytes != null) Interlocked.CompareExchange(ref raceDeformer, new RaceDeformer(bytes), null);
        } catch(Exception ex) {
            Log.Warning(ex, "[skin] couldn't read the race deformer");
        }
        return raceDeformer;
    }

    private Func<string, RaceDeformer.Affine>? ModelReshape(SkinCloud cloud, ushort modelRace) {
        if(raceDeformer?.For(cloud.Race, modelRace) is not { } reshape) return null;
        var cache = new Dictionary<string, RaceDeformer.Affine>();
        return bone => {
            if(cache.TryGetValue(bone, out var cached)) return cached;
            string? parent = bone;
            var transform = RaceDeformer.Affine.Identity;
            for(var steps = 0; parent != null && steps < 64; steps++) {
                if(reshape.TryGetValue(parent, out var found)) { transform = found; break; }
                parent = cloud.Parents.GetValueOrDefault(parent);
            }
            return cache[bone] = transform;
        };
    }

    private BaseHandFile[] BaseHandFiles(ushort race, int objectIndex) {
        if(race == 0) return Array.Empty<BaseHandFile>();
        var races = EnsureRaceDeformer()?.Lineage(race) ?? new[] { race };
        var files = new List<BaseHandFile>();
        var resolve = Interface.GetIpcSubscriber<string, int, string>("Penumbra.ResolveGameObjectPath.V5");
        var available = true;
        foreach(var code in races) {
            var prefix = $"c{code:0000}";
            var equipment = $"chara/equipment/e0000/model/{prefix}e0000";
            var body = $"chara/human/{prefix}/obj/body/b0001/model/{prefix}b0001";
            AddMod(equipment + "_glv.mdl", code);
            AddMod(body + "_glv.mdl", code);
            AddMod(equipment + "_top.mdl", code);
            AddMod(body + "_top.mdl", code);
            files.Add(new BaseHandFile(equipment + "_glv.mdl", equipment + "_glv.mdl", code));
            files.Add(new BaseHandFile(body + "_glv.mdl", body + "_glv.mdl", code));
        }
        return files.ToArray();

        void AddMod(string path, ushort code) {
            if(!available) return;
            try {
                var file = resolve.InvokeFunc(path, objectIndex);
                if(!string.IsNullOrEmpty(file) && !string.Equals(file, path, StringComparison.OrdinalIgnoreCase))
                    files.Add(new BaseHandFile(path, file, code));
            } catch { available = false; }
        }
    }

    internal static bool CompleteHand(IEnumerable<HandPoint> points, int side) {
        var s = SideName[side];
        var palmBone = $"j_te_{s}";
        var middleJoints = Array.ConvertAll(Fingers, finger => $"j_{finger}_b_{s}");
        var fingerTips = Array.ConvertAll(Fingers, finger => $"iv_{finger}_c_{s}");
        var palm = false;
        var digits = 0;
        foreach(var point in points) {
            if(point.Top == palmBone) { palm = true; continue; }
            for(var i = 0; i < Fingers.Length; i++) {
                if(point.Top == middleJoints[i] || point.Top == fingerTips[i]) {
                    digits |= 1 << i;
                    break;
                }
            }
            if(palm && digits == (1 << Fingers.Length) - 1) return true;
        }
        return palm && digits == (1 << Fingers.Length) - 1;
    }

    private void LoadBaseGhostHands(SkinCloud cloud, BaseHandFile[] files, Dictionary<string, int> handBones, List<string> report) {
        foreach(var file in files) {
            if(cloud.GhostHand[0].Length != 0 && cloud.GhostHand[1].Length != 0) break;
            MdlReader model;
            try {
                var bytes = ReadModelBytes(file.File);
                if(bytes == null) continue;
                model = MdlReader.Read(bytes, keepTriangles: handBones.ContainsKey);
            } catch(Exception ex) {
                Log.Debug($"[skin] couldn't read base hand {file.GamePath}: {ex.Message}");
                continue;
            }

            var reshape = ModelReshape(cloud, file.Race);
            for(var side = 0; side < 2; side++) {
                if(cloud.GhostHand[side].Length != 0) continue;
                var meshes = new List<GhostHandMesh>();
                foreach(var mesh in model.Meshes) {
                    if(IsEyesOrMouth(mesh.Material) || IsHairMaterial(mesh.Material)) continue;
                    if(CollectGhostHand(cloud, mesh, handBones, side, reshape) is { } ghost) meshes.Add(ghost);
                }
                if(meshes.Sum(mesh => mesh.Indices.Length) > 27_000 || !CompleteHand(meshes.SelectMany(mesh => mesh.Vertices), side)) continue;
                cloud.GhostHand[side] = meshes.ToArray();
                var source = file.File == file.GamePath ? "game" : "Penumbra";
                report.Add($"{(side == 0 ? "left" : "right")} preview hand from the base model ({source}: {Path.GetFileName(file.GamePath)})");
            }
        }
    }
}
