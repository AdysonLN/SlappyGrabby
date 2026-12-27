using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace GrabbySlappy;

// The bare hands of a race's own models, for a ghost of someone whose hands aren't among what they wear.
internal static unsafe partial class SkinLibrary {
    internal readonly record struct BaseHandFile(string GamePath, string File, ushort Race);

    internal static RaceDeformer? EnsureRaceDeformer() {
        if(Volatile.Read(ref raceDeformer) is { } cached) return cached;
        try {
            var bytes = Data.GetFile(ModPaths.Human)?.Data;
            if(bytes != null) Interlocked.CompareExchange(ref raceDeformer, new RaceDeformer(bytes), null);
        } catch(Exception ex) {
            Log.Warning(ex, "[skin] couldn't read the race deformer");
        }
        return raceDeformer;
    }

    internal static Func<string, RaceDeformer.Affine>? ModelReshape(SkinCloud cloud, ushort modelRace) {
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

    /// <summary>The race and the ones its models are made from, nearest first. (Reads a game file: not on the game's thread.)</summary>
    internal static ushort[] BaseHandRaces(ushort race, string? raceFile) {
        if(race == 0) return [];
        if(raceFile != null && !raceFile.Equals(ModPaths.Human, StringComparison.OrdinalIgnoreCase)) {
            try {
                if(ReadModelBytes(raceFile) is { } bytes) return ModPaths.Lineage(race, bytes);
            } catch(Exception ex) { Log.Warning(ex, "[skin] couldn't read the races for the bare hands"); }
        }
        return EnsureRaceDeformer()?.Lineage(race).ToArray() ?? [race];
    }

    /// <summary>The game's models with a bare hand in them, for each race: its gloves, its body's, its top, its body's.</summary>
    internal static string[] BaseHandModels(ushort[] races) => Array.ConvertAll(races, race => {
        var prefix = $"c{race:0000}";
        var equipment = $"chara/equipment/e0000/model/{prefix}e0000";
        var body = $"chara/human/{prefix}/obj/body/b0001/model/{prefix}b0001";
        return new[] { equipment + "_glv.mdl", body + "_glv.mdl", equipment + "_top.mdl", body + "_top.mdl" };
    }).SelectMany(models => models).ToArray();

    /// <summary>In the order they're tried: a race's from mods (inPlace: what Penumbra has for each of its models), then the game's own gloves.</summary>
    internal static BaseHandFile[] BaseHandFiles(ushort[] races, string[] models, string[] inPlace) {
        var files = new List<BaseHandFile>();
        for(var r = 0; r < races.Length; r++) {
            for(var i = r * 4; i < r * 4 + 4; i++)
                if(!string.IsNullOrEmpty(inPlace[i]) && !string.Equals(inPlace[i], models[i], StringComparison.OrdinalIgnoreCase))
                    files.Add(new BaseHandFile(models[i], inPlace[i], races[r]));
            for(var i = r * 4; i < r * 4 + 2; i++) files.Add(new BaseHandFile(models[i], models[i], races[r]));
        }
        return files.ToArray();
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

    internal static void LoadBaseGhostHands(SkinCloud cloud, BaseHandFile[] files, Dictionary<string, int> handBones, List<string> report) {
        foreach(var file in files) {
            if(cloud.GhostHand[0].Length != 0 && cloud.GhostHand[1].Length != 0) break;
            MdlReader model;
            try {
                var bytes = ReadModelBytes(file.File);
                if(bytes == null) continue;
                model = MdlReader.Read(bytes, keepTriangles: handBones.ContainsKey);
            } catch(Exception ex) {
                Log.Debug($"[skin] couldn't read base hand {file.GamePath}: {ex}");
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
