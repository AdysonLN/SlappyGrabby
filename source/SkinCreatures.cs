using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// A minion's skin: their models aren't people's, so they're read on their own - the bones and the skin as they are,
// nothing human about them.
internal static unsafe partial class SkinLibrary {
    internal sealed class CreatureCloud {
        public readonly Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)> Rest = new();
        public readonly List<string> Bones = new();
        public readonly List<(Vector3 Spot, Vector3 Normal, int[] Bones, float[] Weights)> Points = new();
        public volatile bool Done;
        public string Signature = string.Empty;
        public long CheckedAt;
    }

    // Only the frame uses the map. The worker gets the cloud and sets Done once its points are there.
    private static readonly Dictionary<nint, CreatureCloud> creatureSkins = ByAddress.Map<CreatureCloud>();

    internal static CreatureCloud? CreatureSkin(nint actor) {
        RequestCreatureSkin(actor);
        return creatureSkins.TryGetValue(actor, out var cloud) && cloud.Done ? cloud : null;
    }

    /// <summary>A minion's skin read (once, in the background - again if its model changes).</summary>
    private static unsafe void RequestCreatureSkin(nint actor) {
        if(!Presence.Has(actor)) return;   // (gone since: what it's drawn with isn't there to be read)
        var now = Environment.TickCount64;
        if(creatureSkins.TryGetValue(actor, out var old) && (!old.Done || now - old.CheckedAt < 1000) || Worn(actor) is not { } worn) return;
        if(old != null) {
            old.CheckedAt = now;
            if(worn == old.Signature) return;
        }
        var cloud = new CreatureCloud { Signature = worn, CheckedAt = now };
        creatureSkins[actor] = cloud;
        try {
            var pose = MinionPose(actor, out _);
            var files = ModelFiles(actor);
            if(pose == null || files.Count == 0) { cloud.Done = true; return; }
            foreach(var bone in Skeletons.Of(pose).Rest) if(bone.Name.Length > 0) cloud.Rest[bone.Name] = bone.Model;
            Background.Run("minion's skin", _ => LoadCreatureSkin(cloud, files));
        } catch(Exception ex) {
            Log.Warning($"[leash] couldn't read a minion's model ({ex})");
            cloud.Done = true;
        }
    }

    private static void LoadCreatureSkin(CreatureCloud cloud, List<string> files) {
        try {
            var slots = new Dictionary<string, int>();
            var notes = new List<string>();
            var all = new List<(Vector3 Spot, Vector3 Normal, int[] Bones, float[] Weights)>();
            foreach(var file in files) {
                MdlReader mdl;
                try {
                    if(ReadModel(file, rigidToo: true) is not { } read) continue;
                    mdl = read;
                } catch(Exception ex) { notes.Add($"{System.IO.Path.GetFileName(file)}: unreadable ({ex.GetType().Name})"); continue; }
                var points = 0;
                var unknownBones = new HashSet<string>();
                foreach(var mesh in mdl.Meshes) {
                    // (eyes and all: anywhere on a minion's a place for it)
                    if(mesh.Bones.Length == 0 && mesh.Vertices.Count > 0) { unknownBones.Add("(no bone table)"); continue; }
                    foreach(var (p, normal, indices, weights) in mesh.Vertices) {
                        points++;
                        var n = Math.Min(indices.Length, weights.Length);
                        var used = new List<int>();
                        var ws = new List<float>();
                        for(var k = 0; k < n; k++) {
                            if(weights[k] <= 0 || indices[k] >= mesh.Bones.Length) continue;
                            var bone = mesh.Bones[indices[k]];
                            if(!cloud.Rest.ContainsKey(bone)) { unknownBones.Add(bone); continue; }
                            if(!slots.TryGetValue(bone, out var slot)) { slot = slots[bone] = cloud.Bones.Count; cloud.Bones.Add(bone); }
                            used.Add(slot);
                            ws.Add(weights[k]);
                        }
                        if(used.Count == 0) continue;
                        var total = 0f;
                        foreach(var w in ws) total += w;
                        for(var k = 0; k < ws.Count; k++) ws[k] /= total;
                        all.Add((p, normal, used.ToArray(), ws.ToArray()));
                    }
                }
                notes.Add($"{System.IO.Path.GetFileName(file)}: {mdl.Meshes.Count} meshes, {points} points{(unknownBones.Count > 0 ? $", bones not in its skeleton: {string.Join(" ", unknownBones)}" : string.Empty)}");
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
