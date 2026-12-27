using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace GrabbySlappy;

// The ghost from what they wear, then a race's own models for a hand that isn't there.
internal static unsafe partial class SkinLibrary {
    internal readonly record struct BaseHandFile(string GamePath, string File, ushort Race);
    private static readonly Dictionary<string, int> handBones = HandSides();

    private static Dictionary<string, int> HandSides() {
        var sides = new Dictionary<string, int>();
        for(var side = 0; side < 2; side++) {
            var s = side == 0 ? "l" : "r";
            sides[$"j_te_{s}"] = sides[$"j_oya_a_{s}"] = sides[$"j_oya_b_{s}"] = side;
            foreach(var finger in new[] { "hito", "naka", "kusu", "ko" })
                sides[$"j_{finger}_a_{s}"] = sides[$"j_{finger}_b_{s}"] = sides[$"iv_{finger}_c_{s}"] = side;
        }
        return sides;
    }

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

    // Keep every piece round a joint. For a hand take one whole glove, then the fullest other hand.
    private static SkinCloud.GhostMeshes WornGhost(SkinCloud cloud) {
        var ghost = new SkinCloud.GhostMeshes();
        for(var side = 0; side < 2; side++) {
            var elbows = new List<GhostHandMesh>();
            var knees = new List<GhostHandMesh>();
            var feet = new List<GhostHandMesh>();
            var best = (Glove: false, Points: 0);
            foreach(var worn in cloud.Outfit!.Slots.Span) {
                if(worn.Input.Hidden || worn.Model == null) continue;
                var slot = SlotOf(Path.GetFileName(worn.Input.GamePath ?? worn.Input.File));
                var arm = slot is "glv" or "top" or "body";
                var leg = slot is "sho" or "dwn" or "top" or "body";
                if(!arm && !leg) continue;
                var reshape = worn.MadeFor != 0 && worn.MadeFor != cloud.Race;
                var count = cloud.HandCounts[side].GetValueOrDefault(worn.Slot);
                var rank = (slot == "glv", count);
                var hand = arm && count > 0 && rank.CompareTo(best) > 0 ? new List<GhostHandMesh>() : null;
                foreach(var skin in cloud.Meshes) {
                    if(skin.Slot != worn.Slot || skin.HiddenBody || skin.Mesh.Triangles.IsEmpty) continue;
                    var mesh = skin.Mesh;
                    if(hand != null && CollectGhostHand(cloud, mesh, handBones, side, reshape) is { } palm) hand.Add(palm);
                    if(arm && CollectGhostElbow(cloud, mesh, side, reshape) is { } elbow) elbows.Add(elbow);
                    if(leg && CollectGhostLeg(cloud, mesh, side, true, reshape) is { } foot) feet.Add(foot);
                    if(leg && CollectGhostLeg(cloud, mesh, side, false, reshape) is { } knee) knees.Add(knee);
                }
                if(hand is not { Count: > 0 } || hand.Sum(m => m.Indices.Length) > 27_000) continue;
                best = rank;
                ghost.Hand[side] = hand.ToArray();
            }
            if(elbows.Sum(m => m.Indices.Length) <= 27_000) ghost.Elbow[side] = elbows.ToArray();
            if(knees.Sum(m => m.Indices.Length) <= 27_000) ghost.Knee[side] = knees.ToArray();
            if(feet.Sum(m => m.Indices.Length) <= 60_000) ghost.Foot[side] = feet.ToArray();
        }
        return ghost;
    }

    private static string? LoadBaseGhostHands(SkinCloud cloud, SkinCloud.GhostMeshes ghost, Ape.BodyReader reader,
        BaseHandFile[] files, WornLooks.Files revisions) {
        string? note = null;
        foreach(var file in files) {
            if(ghost.Hand[0].Length != 0 && ghost.Hand[1].Length != 0 || Background.Stopping.IsCancellationRequested) break;
            Ape.BoundSlot slot;
            try {
                revisions.Add(file.File);
                // Same skeleton and collection's race file. No worn attributes or shape swaps on a base glove.
                var input = cloud.Input! with { Slots = [new(2, new(file.File, file.GamePath), file.Race)] };
                slot = reader.Open(input).Slots.Span[0];
            } catch(Exception ex) {
                Log.Debug($"[skin] couldn't read base hand {file.GamePath}: {ex}");
                continue;
            }
            if(slot.Model is not { } model) continue;
            var reshape = file.Race != cloud.Race;
            var hands = new List<SkinMesh>();
            foreach(var mesh in slot.Meshes.Span) {
                if(mesh.Source.Slots == 0 || IsEyesOrMouth(mesh.Source.Material) || IsHairMaterial(mesh.Source.Material)) continue;
                var hand = new SkinMesh(mesh, model, uint.MaxValue, bare: true);
                if(Array.Exists(hand.Bones, handBones.ContainsKey)) hands.Add(hand);
            }
            for(var side = 0; side < 2; side++) {
                if(ghost.Hand[side].Length != 0) continue;
                var meshes = new List<GhostHandMesh>();
                foreach(var mesh in hands)
                    if(CollectGhostHand(cloud, mesh, handBones, side, reshape) is { } palm) meshes.Add(palm);
                if(meshes.Sum(mesh => mesh.Indices.Length) > 27_000 || !CompleteHand(meshes.SelectMany(mesh => mesh.Vertices), side)) continue;
                ghost.Hand[side] = meshes.ToArray();
                var source = file.File == file.GamePath ? "game" : "Penumbra";
                note += $"\n{(side == 0 ? "left" : "right")} preview hand from the base model ({source}: {Path.GetFileName(file.GamePath)})";
            }
        }
        return note;
    }
}
