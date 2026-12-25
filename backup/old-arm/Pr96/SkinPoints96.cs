using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// PR 96's side of SkinPoints.cs (its own version of what's changed there): see Arm96.cs.
public sealed partial class Plugin {
    // the bone a skin point goes with: its part's, or on the torso (none there) the torso bone it follows most. -1: none
    private static unsafe int SkinBoneOf(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex v) {
        if(v.PartBone.Length > 0) return BoneIndex(body, pose, v.PartBone);
        var (bone, most) = (-1, 0f);
        for(var k = 0; k < v.Bones.Length; k++) {
            if(v.Weights[k] <= most || !TorsoBones.Contains(cloud.BoneNames[v.Bones[k]])) continue;
            var index = BoneIndex(body, pose, cloud.BoneNames[v.Bones[k]]);
            if(index >= 0) (bone, most) = (index, v.Weights[k]);
        }
        return bone;
    }

    /// <summary>A bone of the inside of the mouth: the gums, the tongue.</summary>
    private static bool MouthInside(string bone) =>
        bone.StartsWith("j_f_haguki", StringComparison.Ordinal) || bone.StartsWith("j_f_bero", StringComparison.Ordinal);

    private static bool HiddenBody(string gamePath) =>
        System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(gamePath), @"^c\d{4}b0003", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private void LoadSkin96(SkinCloud cloud, List<string> files, Dictionary<string, string> gamePaths, BaseHandFile[] baseHands) {
        // a file's name for its race / slot: the game path it stands in for, if known
        string Known(string file) => gamePaths.TryGetValue(file, out var game) && !string.IsNullOrEmpty(game) ? game : file;
        var parts = SkinBones();
        var report = new List<string>();
        // per part: each file's vertices for it (only the file with the most is kept - the body, not a piercing)
        var found = new Dictionary<ZoneKind, Dictionary<string, List<SkinVertex>>>();   // by part: each mesh's points
        var eveMeshes = new HashSet<string>();   // (those with the material of Eve's penis)
        var groupNames = new Dictionary<string, string>();
        var handFound = new[] { new Dictionary<string, List<HandPoint>>(), new Dictionary<string, List<HandPoint>>() };
        var armEnds = new List<SkinVertex>();
        var ghostFound = new[] { new Dictionary<string, List<GhostHandMesh>>(), new Dictionary<string, List<GhostHandMesh>>() };
        // (every piece worn there: what's under another isn't seen - the ghost's hidden behind it as the piece is)
        var elbows = new[] { new List<GhostHandMesh>(), new List<GhostHandMesh>() };
        var handBones = new Dictionary<string, int>();
        for(var side = 0; side < 2; side++) {
            var sn = side == 0 ? "l" : "r";
            handBones[$"j_te_{sn}"] = side;
            foreach(var f in new[] { "hito", "naka", "kusu", "ko" }) { handBones[$"j_{f}_a_{sn}"] = side; handBones[$"j_{f}_b_{sn}"] = side; handBones[$"iv_{f}_c_{sn}"] = side; }
            handBones[$"j_oya_a_{sn}"] = side; handBones[$"j_oya_b_{sn}"] = side;
        }
        var used = new List<int>();   // (one vertex's bones and weights: the same two lists for all of them)
        var ws = new List<float>();
        var boneSlot = new Dictionary<string, int>();
        int Slot(string bone) {
            if(boneSlot.TryGetValue(bone, out var slot)) return slot;
            boneSlot[bone] = cloud.BoneNames.Count;
            cloud.BoneNames.Add(bone);
            return cloud.BoneNames.Count - 1;
        }
        try {
            EnsureRaceDeformer();
            // a renamed mod file doesn't say its race: assume the one most of the other models are made for
            // (other than the character's own - e.g. Midlander-woman bodies worn by every race)
            var votes = new Dictionary<ushort, int>();
            foreach(var file in files) {
                var race = RaceDeformer.RaceOf(Known(file));
                if(race != 0 && race != cloud.Race) votes[race] = votes.GetValueOrDefault(race) + 1;
            }
            ushort guessRace = cloud.Race;
            var bestVotes = 0;
            foreach(var (race, n) in votes) if(n > bestVotes) { bestVotes = n; guessRace = race; }
            foreach(var file in files) {
                // (the low-poly body every character has loaded and never drawn - b0003: none of it is skin you see. It's all of a
                // body, up to some cm off the drawn one: a hand lay on it, and the drawn skin under it counted as covered)
                if(HiddenBody(Known(file))) continue;
                var shortName = Path.GetFileName(file);
                if(Known(file) != file) shortName += $" (as {Path.GetFileName(Known(file))})";
                var named = RaceDeformer.RaceOf(Known(file));
                var modelRace = named != 0 ? named : guessRace;
                var reshape = ModelReshape(cloud, modelRace);
                var slot = SlotOf(Path.GetFileName(Known(file)));
                var handModel = slot is "glv" or "top" or "body";
                var ghostModel = cloud.IncludeGhostHand && handModel;
                var masked = cloud.Masks.TryGetValue(file, out var mask);
                MdlReader mdl;
                try {
                    var bytes = ReadModelBytes(file);
                    if(bytes == null) { report.Add($"{shortName}: not found ({file})"); continue; }
                    mdl = masked
                        ? MdlReader.Read(bytes, shown: mask, keepTriangles: cloud.Mesh != null ? _ => true : bone => IsDroolBone(bone) || (ghostModel && (handBones.ContainsKey(bone) || ElbowBone(bone))))
                        : MdlReader.Read(bytes, keepTriangles: ghostModel ? bone => handBones.ContainsKey(bone) || ElbowBone(bone) : null);
                } catch(Exception ex) {
                    report.Add($"{shortName}: unreadable ({ex.GetType().Name}: {file})");
                    Log.Warning($"[skin] couldn't read {file}: {ex}");
                    continue;
                }
                // Include mouth materials here only. Other pickers still exclude them.
                foreach(var mesh in mdl.Meshes)
                    if(!mesh.Hidden && Array.Exists(mesh.Bones, IsDroolBone))
                        CollectDroolMesh(cloud, mesh, reshape);
                int vertices = 0, handCount = 0;
                // which slot it is: rings, bracelets, earrings... are worn on the body, they aren't its skin;
                // the hands' skin is in the gloves / hands model (or a body model)
                var jewelry = slot is "ear" or "nek" or "wrs" or "rir" or "ril";
                var counts = new Dictionary<ZoneKind, int>();
                // (hair: only the hair on the head - to rest a hand on it; eyes, lashes, the inside of the mouth: not skin)
                var skinMeshes = mdl.Meshes.FindAll(m => !IsEyesOrMouth(m.Material));
                for(var meshNo = 0; meshNo < skinMeshes.Count; meshNo++) {
                    var mesh = skinMeshes[meshNo];
                    if(ghostModel && !mesh.Hidden && mesh.Triangles is { Count: > 0 })
                        for(var side = 0; side < 2; side++)
                            if(CollectGhostHand(cloud, mesh, handBones, side, reshape) is { } ghost) {
                                if(!ghostFound[side].TryGetValue(file, out var models)) ghostFound[side][file] = models = new();
                                models.Add(ghost);
                            }
                    if(ghostModel && !mesh.Hidden && mesh.Triangles is { Count: > 0 })
                        for(var side = 0; side < 2; side++)
                            if(CollectGhostElbow(cloud, mesh, side, reshape) is { } band) elbows[side].Add(band);
                    if(mesh.Hidden) continue;   // (none of it drawn - every piece hidden by an attribute, as partial undress does: not on the body now)
                    // each mesh on its own (a model can hold the body and an accessory - a chain, a piercing - side by side)
                    var group = $"{file}#{meshNo}";
                    groupNames[group] = $"{Path.GetFileName(file)} mesh {meshNo}{(mesh.Material.Length > 0 ? $" ({Path.GetFileName(mesh.Material)})" : string.Empty)}";
                    var nails = IsNailMaterial96(mesh.Material);
                    var hairMesh = IsHairMaterial(mesh.Material);
                    var ownSkin = IsSkinMaterial(mesh.Material);
                    if(mesh.Material.Contains(EveShaftMaterial, StringComparison.OrdinalIgnoreCase)) eveMeshes.Add(group);
                    var model = StringComparer.OrdinalIgnoreCase.GetHashCode(group);   // (the piece itself: one mesh of one model - a jacket and the top under it can be one file)
                    var drawnAt = cloud.Mesh != null && masked && mesh.Triangles != null ? new int[mesh.Vertices.Count] : null;   // (each point's place in cloud.Mesh; -1: not skin to lie on)
                    if(drawnAt != null) Array.Fill(drawnAt, -1);
                    var pointNo = -1;
                    foreach(var (p, normal, slots, weights) in mesh.Vertices) {
                        pointNo++;
                        vertices++;
                        var n = Math.Min(slots.Length, weights.Length);
                        // the hands: a point that mostly follows one hand / finger bone, kept in that bone's own space
                        var armEnd = false;
                        var top = -1;
                        for(var k = 0; k < n; k++) if(slots[k] < mesh.Bones.Length && (top < 0 || weights[k] > weights[top])) top = k;
                        if(handModel && top >= 0 && weights[top] >= 0.5f && handBones.TryGetValue(mesh.Bones[slots[top]], out var handSide) &&
                            cloud.Rest.ContainsKey(mesh.Bones[slots[top]])) {
                            // (nails aren't the finger: a long nail would stop the finger short of the skin)
                            if(nails) continue;
                            var hp = HandPointOf(cloud, mesh.Bones, slots, weights, n, mesh.Bones[slots[top]], p, reshape);
                            if(hp == null || PastFingertip(cloud, hp)) continue;
                            if(!handFound[handSide].TryGetValue(file, out var handList)) handFound[handSide][file] = handList = new();
                            handList.Add(hp);
                            handCount++;
                            armEnd = true;
                        }
                        // hair: only on the head, as skin to rest a hand on (pubic hair, fur: nothing)
                        // (on the head: mostly following its bones - one, or a few where a lock's bones meet)
                        if(hairMesh) {
                            var onHead = 0f;
                            for(var k = 0; k < n; k++)
                                if(weights[k] > 0 && slots[k] < mesh.Bones.Length && HeadBone(mesh.Bones[slots[k]])) onHead += weights[k];
                            if(top < 0 || onHead < 0.5f) continue;
                        }
                        // the inside of the mouth (the gums, the tongue - some faces have it in the skin's own material): not skin
                        if(top >= 0 && MouthInside(mesh.Bones[slots[top]])) continue;
                        // how much this vertex follows each part: its weights on that part's bones
                        ZoneKind? kind = null;
                        var partBone = string.Empty;
                        float best = 0, sum = 0, armMost = 0, onArm = 0;
                        var armBone = string.Empty;
                        for(var k = 0; k < n; k++) {
                            if(weights[k] <= 0 || slots[k] >= mesh.Bones.Length) continue;
                            sum += weights[k];
                            if(ArmOrHandSide(mesh.Bones[slots[k]]) >= 0) {
                                onArm += weights[k];
                                if(weights[k] > armMost) (armMost, armBone) = (weights[k], mesh.Bones[slots[k]]);
                            }
                            if(parts.TryGetValue(mesh.Bones[slots[k]], out var partKind) && weights[k] > best) { best = weights[k]; kind = partKind; partBone = mesh.Bones[slots[k]]; }
                        }
                        // ears / the tail: only what mostly follows them (not the head's or the hips' skin next to them)
                        if(kind is ZoneKind.Ears or ZoneKind.Tail && sum > 0 && best / sum < 0.4f) { kind = null; best = 0; }
                        // the torso (waist, belly, hips, chest): for the arms to stay out of
                        if(kind == null || best < 0.05f) {
                            // the torso (for the arms to stay out of) and the rest of the body's skin (arms, legs, neck...):
                            // by its weights on those bones together (at a joint a point is split between two of them)
                            float torsoWeight = 0, touchWeight = 0, topTouch = 0;
                            var touchBone = string.Empty;
                            for(var k = 0; k < n; k++) {
                                if(weights[k] <= 0 || slots[k] >= mesh.Bones.Length) continue;
                                var bone = mesh.Bones[slots[k]];
                                if(TorsoBones.Contains(bone)) torsoWeight += weights[k];
                                if(TouchBone(bone)) {
                                    touchWeight += weights[k];
                                    if(weights[k] > topTouch) { topTouch = weights[k]; touchBone = bone; }
                                }
                            }
                            if(sum > 0 && torsoWeight / sum >= 0.5f) { kind = ZoneKind.Body; best = 1; }
                            else if(sum > 0 && touchWeight / sum >= 0.5f) { kind = ZoneKind.Skin; best = 1; partBone = touchBone; }
                        }
                        // (...and what's left of the arms: the forearm's end hangs on the wrist's helper bone. With no skin from there on, a
                        // click on your own wrist or hand went through to what's behind it, and a hand sliding down the arm fell off it)
                        if(armEnd || ((kind == null || best < 0.05f) && !jewelry && !nails && !hairMesh && sum > 0 && onArm / sum >= 0.5f))
                            (armEnd, kind, best, partBone) = (true, ZoneKind.Skin, 1, armBone);
                        if(kind == null || best < 0.05f || sum <= 0) continue;
                        // keep every bone it's weighted to (the game blends them all)
                        used.Clear();
                        ws.Clear();
                        for(var k = 0; k < n; k++) {
                            if(weights[k] <= 0 || slots[k] >= mesh.Bones.Length) continue;
                            var bone = mesh.Bones[slots[k]];
                            if(!cloud.Rest.ContainsKey(bone)) continue;
                            used.Add(Slot(bone));
                            ws.Add(weights[k]);
                        }
                        if(used.Count == 0) continue;
                        var total = 0f;
                        foreach(var w in ws) total += w;
                        for(var k = 0; k < ws.Count; k++) ws[k] /= total;
                        // made for another race: reshaped onto this skeleton first, per bone by its weights (as the game does)
                        var pos = p;
                        var facing = normal;
                        if(reshape != null) {
                            pos = Vector3.Zero;
                            facing = Vector3.Zero;
                            for(var k = 0; k < used.Count; k++) {
                                var m = reshape(cloud.BoneNames[used[k]]);
                                pos += m.Apply(p) * ws[k];
                                facing += (m.Apply(normal) - m.Apply(Vector3.Zero)) * ws[k];
                            }
                            facing = facing.LengthSquared() > 1e-8f ? Vector3.Normalize(facing) : Vector3.Zero;
                        }
                        var list = armEnds;
                        if(!armEnd) {
                            if(!found.TryGetValue(kind.Value, out var byFile)) found[kind.Value] = byFile = new();
                            if(!byFile.TryGetValue(group, out var inGroup)) byFile[group] = inGroup = new();
                            list = inGroup;
                        }
                        // (skin to rest a hand on: which touch zone it's in - by the bone it follows most)
                        var area = kind is ZoneKind.Body or ZoneKind.Skin && top >= 0
                            ? AreaOf(mesh.Bones[slots[top]], facing.LengthSquared() > 1e-8f ? facing : normal, hairMesh) : TouchArea.None;
                        list.Add(new SkinVertex { Rest = pos, RestNormal = facing, Bones = used.ToArray(), Weights = ws.ToArray(), Kind = kind.Value, PartBone = partBone, Area = area, OwnSkin = ownSkin, Model = model, ArmEnd = armEnd });
                        if(!armEnd) counts[kind.Value] = counts.GetValueOrDefault(kind.Value) + 1;
                        if(drawnAt != null && (ZoneDef.Touchable(kind.Value) || kind is ZoneKind.Breasts or ZoneKind.Butt))
                            drawnAt[pointNo] = cloud.Mesh!.Add(pos, facing.LengthSquared() > 1e-8f ? facing : normal, used, ws, model, top >= 0 ? ArmOrHandSide(mesh.Bones[slots[top]]) : -1, armEnd);
                    }
                    if(drawnAt != null)
                        for(var t = 0; t + 2 < mesh.Triangles!.Count; t += 3) {
                            int a = mesh.Triangles[t], b = mesh.Triangles[t + 1], c = mesh.Triangles[t + 2];
                            if(a < 0 || b < 0 || c < 0 || drawnAt[a] < 0 || drawnAt[b] < 0 || drawnAt[c] < 0) continue;
                            cloud.Mesh!.Triangles.Add(drawnAt[a]); cloud.Mesh.Triangles.Add(drawnAt[b]); cloud.Mesh.Triangles.Add(drawnAt[c]);
                        }
                }
                var parts2 = new List<string>();
                foreach(var (k, c) in counts) parts2.Add($"{k} {c}");
                if(handCount > 0) parts2.Add($"Hands {handCount}");
                report.Add($"{shortName} (v{mdl.Version & 0xFF}, race {modelRace:0000}{(named == 0 ? " (guessed)" : string.Empty)}{(reshape != null ? $" -> {cloud.Race:0000}" : string.Empty)}): {mdl.Meshes.Count} meshes, {vertices} verts{(cloud.Masks.TryGetValue(file, out var shownMask) ? $" (drawn: {mdl.Meshes.Sum(m => m.Vertices.Count)} of {mdl.Meshes.Sum(m => m.Total)}; attributes {shownMask.Attributes:x}, shapes {shownMask.Shapes:x})" : string.Empty)}{(parts2.Count > 0 ? ", " + string.Join(", ", parts2) : string.Empty)}");
                if(LoggingOn) Log.Warning($"[skin] {Path.GetFileName(file)}: {report[^1]}"); else Log.Information($"[skin] {file}: {report[^1]}");
            }
            var kept = new List<string>();
            cloud.EveShaft = EveShaftWorn(found.GetValueOrDefault(ZoneKind.Penis), eveMeshes);
            cloud.BulgeBone = BulgeBoneWorn(cloud, found, out var bulgeWhy);
            kept.Add($"belly bulging by {(cloud.BulgeBone ? BulgeBoneName : "the spine")} ({bulgeWhy})");
            if(LoggingOn) Log.Warning($"[skin] {kept[^1]}, Eve's shaft {cloud.EveShaft}");
            for(var side = 0; side < 2; side++) {
                var visibleHand = ghostFound[side]
                    .Where(entry => handFound[side].TryGetValue(entry.Key, out var points) &&
                        CompleteHand(points, side) && entry.Value.Sum(mesh => mesh.Indices.Length) <= 27_000)
                    .OrderByDescending(entry => SlotOf(Path.GetFileName(Known(entry.Key))) == "glv")
                    .ThenByDescending(entry => handFound[side][entry.Key].Count)
                    .FirstOrDefault();
                if(visibleHand.Value != null) cloud.GhostHand[side] = visibleHand.Value.ToArray();
                if(elbows[side].Sum(mesh => mesh.Indices.Length) <= 27_000) cloud.GhostElbow[side] = elbows[side].ToArray();

                string? bestFile = null;
                foreach(var (file, list) in handFound[side]) if(bestFile == null || list.Count > handFound[side][bestFile].Count) bestFile = file;
                if(bestFile == null) continue;
                var chosen = handFound[side][bestFile];
                // only a real hand: plenty of points, on the palm and on at least three fingers (a cuff or a bit of
                // sleeve weighted to the wrist isn't one)
                var fingersCovered = new HashSet<string>();
                var onPalm = 0;
                foreach(var hp in chosen) {
                    if(hp.Top.StartsWith("j_te_", StringComparison.Ordinal)) onPalm++;
                    else fingersCovered.Add(hp.Top.Split('_')[1]);
                }
                var sideName = side == 0 ? "left" : "right";
                // (gloves are low on points: fewer will do there)
                var glove = SlotOf(Path.GetFileName(Known(bestFile))) == "glv";
                if(chosen.Count < (glove ? 80 : 300) || onPalm < (glove ? 10 : 40) || fingersCovered.Count < 3) {
                    kept.Add($"no {sideName} hand (best: {Path.GetFileName(bestFile)}, {chosen.Count} pts, {onPalm} on the palm, {fingersCovered.Count} fingers - not a hand)");
                    continue;
                }
                var step = Math.Max(1f, chosen.Count / 600f);
                for(var f = 0f; f < chosen.Count; f += step) cloud.Hand[side].Add(chosen[(int)f]);
                kept.Add($"{sideName} hand from {Path.GetFileName(bestFile)}");
            }
            if(baseHands.Length > 0) LoadBaseGhostHands(cloud, baseHands, handBones, kept);
            // the thighs come from one model (the one covering them most - stockings, say); what the others have of them
            // is still skin to rest a hand on
            if(found.TryGetValue(ZoneKind.Thighs, out var thighFiles) && thighFiles.Count > 1) {
                string? thighBest = null;
                var thighCover = new Dictionary<string, int>();
                foreach(var (file, list) in thighFiles) { thighCover[file] = Coverage(list); if(thighBest == null || thighCover[file] > thighCover[thighBest]) thighBest = file; }
                if(!found.TryGetValue(ZoneKind.Skin, out var skinFiles)) found[ZoneKind.Skin] = skinFiles = new();
                foreach(var (file, list) in thighFiles) {
                    if(file == thighBest) continue;
                    var moved = new List<SkinVertex>();
                    foreach(var v in list) { v.Kind = ZoneKind.Skin; moved.Add(v); }
                    skinFiles[file + "#thighs"] = moved;
                    groupNames[file + "#thighs"] = groupNames.GetValueOrDefault(file, file) + " (thighs)";
                }
                foreach(var file in new List<string>(thighFiles.Keys)) if(file != thighBest) thighFiles.Remove(file);
            }
            // (evenly by area: one point per small cube - a dense mesh in one place mustn't leave another bare)
            void ThinOut(List<SkinVertex> points) {
                var taken = new Dictionary<(int, int, int), SkinVertex>();
                const float cube = 0.012f;
                foreach(var v in points) {
                    var key = ((int)MathF.Floor(v.Rest.X / cube), (int)MathF.Floor(v.Rest.Y / cube), (int)MathF.Floor(v.Rest.Z / cube));
                    if(taken.TryGetValue(key, out var first)) {
                        // (one left out right on the kept one, facing the other way: the kept one is a two-sided sheet's)
                        if(Vector3.DistanceSquared(first.Rest, v.Rest) < 0.002f * 0.002f && Vector3.Dot(first.RestNormal, v.RestNormal) < -0.5f) first.TwoSided = true;
                        continue;
                    }
                    taken[key] = v;
                    cloud.Vertices.Add(v);
                }
            }
            var onePiece = new Dictionary<int, int[]>();   // (each piece's [piece], shared by all the cubes only it is in)
            foreach(var (kind, byFile) in found) {
                // (what's worn over the body, from every model - not hair, ears, a tail or a penis: they aren't worn over it)
                if(kind is not (ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Penis or ZoneKind.Balls))
                    foreach(var list in byFile.Values)
                        foreach(var v in list) {
                            if(v.OwnSkin || v.Area == TouchArea.Hair) continue;
                            var cube = CubeKey(v.Rest, 0.01f);
                            if(!cloud.Worn.TryGetValue(cube, out var pieces)) cloud.Worn[cube] = onePiece.TryGetValue(v.Model, out var one) ? one : onePiece[v.Model] = [v.Model];
                            else if(Array.IndexOf(pieces, v.Model) < 0) cloud.Worn[cube] = [.. pieces, v.Model];
                        }
                // the model that covers the most of that part (by area: a detailed chain / piercing has lots of points
                // but covers little - the body covers it all)
                var cover = new Dictionary<string, int>();
                foreach(var (file, list) in byFile) cover[file] = Coverage(list);
                string? bestFile = null;
                foreach(var file in byFile.Keys) if(bestFile == null || cover[file] > cover[bestFile]) bestFile = file;
                var chosen = byFile[bestFile!];
                // the penis can be split over several models (shaft, head, skin...): all of them covering a real piece;
                // the rest of the body's skin is over several (arms in the top / gloves, legs in the trousers...): all of
                // those covering more than a hand's area
                if(kind is ZoneKind.Penis or ZoneKind.Skin or ZoneKind.Body) {
                    var merged = new List<SkinVertex>(chosen);
                    var from = new List<string> { groupNames.GetValueOrDefault(bestFile!, bestFile!) };
                    foreach(var (file, list) in byFile)
                        if(file != bestFile && (kind == ZoneKind.Penis ? cover[file] >= cover[bestFile!] / 4 : cover[file] >= 40)) {
                            merged.AddRange(list);
                            from.Add(groupNames.GetValueOrDefault(file, file));
                        }
                    chosen = merged;
                    bestFile = string.Join(" + ", from);
                }
                // thin out (drawing / searching every vertex isn't needed); the body's skin evenly by area
                if(kind is ZoneKind.Skin or ZoneKind.Body) ThinOut(chosen);
                else {
                    var step = Math.Max(1f, (float)chosen.Count / MaxPointsPerPart);
                    var kindFrom = cloud.Vertices.Count;
                    for(var f = 0f; f < chosen.Count; f += step) cloud.Vertices.Add(chosen[(int)f]);
                    if(ZoneDef.Touchable(kind) || ZoneDef.GlidesOver(kind)) MarkLined(cloud.Vertices, kindFrom, chosen);
                }
                kept.Add($"{kind} from {(kind is ZoneKind.Penis or ZoneKind.Skin or ZoneKind.Body ? bestFile : groupNames.GetValueOrDefault(bestFile!, bestFile!))}");
            }
            ThinOut(armEnds);   // (after all the others: those keep their places in the list)
            MeasureAlongShaft(cloud);
            if(cloud.EveShaft) cloud.Fit = FitShaft(cloud);
            cloud.HasTail = cloud.Vertices.Exists(v => v.Kind == ZoneKind.Tail);
            for(var i = 0; i < cloud.Vertices.Count; i++) cloud.Vertices[i].Index = i;
            cloud.RestGrid = MakeRestGrid(cloud);
            cloud.Row = new SkinFlat(cloud);
            if(cloud.Mesh != null) MakeSkinPatches(cloud.Mesh);
            cloud.Note = $"Drawn as race {cloud.Race:0000} ({cloud.RaceFrom}).\nUsing: {(kept.Count > 0 ? string.Join(", ", kept) : "nothing")}.\n" + string.Join("\n", report);
        } catch(Exception ex) {
            Log.Warning(ex, "Reading the skin failed.");
            cloud.Note = $"Reading the skin failed: {ex.Message}\n" + string.Join("\n", report);
        } finally {
            cloud.Done = true;
        }
    }
    private const float PickFacesAway = -0.15f;      // (...nor skin turned this far from the camera: the cosine)
    private const float PickPointGap = 0.015f;       // (m: as far as nearer skin covers round each of its points, for that - up to
    private const int PickCoverSpan = 8;              //  this many squares)

    private const float SlideOntoArm = 1.5f;   // (sliding on yourself, over the shoulder onto your other arm: this far at once, in upper arm lengths)
    private const float SlideOffBelow = 0.25f;  // (...from no lower than this under the shoulder's joint, in the same)
    private const float SlideByShoulder = 0.5f; // (...this near that joint, that arm counts from there on wherever nothing else is under the mouse)
    private const float SlideOntoHeld = 0.5f;   // (...onto your other arm while its hand holds you too: this far at once, however it got there)

    private bool MeshPick96(Vector2 mouse, Vector3 camera, IEnumerable<nint> actors, out nint actor, out ZoneKind kind, out int side, out int vertex,
        int? hand = null) {
        actor = 0; kind = default; side = -1; vertex = -1;
        if(!ScreenProjection.TryGet(out var projection)) return false;
        var pickHand = hand ?? PickHandNow;
        pickCalls++;
        // every skin point near the mouse; the front layer is the ones within a few cm of the nearest to the camera
        // (the far side of an arm / thigh / the body is further back than that); of those, the one nearest the mouse
        var wide = Math.Clamp(config.PickDistance, 2f, 200f) * UiScale;
        pickCandidates.Clear();
        pickDepths.Clear();
        var cell = 7f * UiScale;
        var coverNearest = float.MaxValue;
        void Cover(Vector2 screen, float depth) {
            var key = ((int)MathF.Floor(screen.X / cell), (int)MathF.Floor(screen.Y / cell));
            if(!pickDepths.TryGetValue(key, out var was) || depth < was) pickDepths[key] = depth;
            coverNearest = MathF.Min(coverNearest, depth);
        }
        var focal = 0f;   // (pixels a metre at a metre from the camera: from the first point put on the screen)
        var nearestDepth = float.MaxValue;
        var under = PickUnderCursor * UiScale;
        var nearestUnder = float.MaxValue;   // (the nearest to the camera of the skin right under the cursor, found so far)
        // whose skin could be under the mouse, and how near the camera the nearest of it could be - then looked at
        // nearest first: once one's skin is found there, in front of anything the ones behind could have, those aren't
        // looked at at all (the one in front is the one picked - two close together cost one, not two)
        pickBodies.Clear();
        // (only those near you: in a crowd, everyone on the screen near the mouse was looked at - the skin of thirty bodies,
        // a pick at a time. Yourself always; others within this far of you)
        var near = NearYou();
        var pickSelf = near.Self;
        // (a hand resting on the skin, sliding with the mouse: neither of your arms is under the mouse for it, nor in the way.
        // Its own: on top of your own head it's in front, and the hand slid onto it and chased itself. Your other one, hanging
        // at your waist or moving in front of the spot: the hand hopped onto it and back. That one counts once the hand has
        // been on it, and where it gets onto it over the skin: down from the shoulder - or that hand lies on you, and it slides into it)
        var stroking = press is { Grabbing: true, Touch.Releasing: false };
        var slidesFree = stroking && SlidesFree(press!.Target.Actor);
        int strokedArm = -1, armAhead = -1, armHeld = -1;
        Vector3 heldFrom = default;   // (...from where the hand is now, model space, and how far)
        var heldReach = 0f;
        var armFrom = Vector3.Zero;   // (...that arm's shoulder joint, rest pose)
        var armReach = 0f;            // (...and how far down from it the arm counts)
        if(stroking && press!.Target.Actor == pickSelf && press.Touch is { } stroke && stroke.ClickedVertex >= 0 && skins.TryGetValue(pickSelf, out var strokedSkin) &&
           strokedSkin == stroke.ClickedCloud && stroke.ClickedVertex < strokedSkin.Vertices.Count) {
            var on = strokedSkin.Vertices[stroke.ClickedVertex];
            if(ArmOrHandSide(on.PartBone) is var onArm && onArm == 1 - stroke.Side) press.Arm = onArm;
            strokedArm = press.Arm;
            if(strokedArm < 0 && strokedSkin.Rest.TryGetValue($"j_ude_a_{SideName[1 - stroke.Side]}", out var upper) && strokedSkin.Rest.TryGetValue($"j_ude_b_{SideName[1 - stroke.Side]}", out var lower)) {
                var armLong = Vector3.Distance(upper.At, lower.At);
                press.ByShoulder |= Vector3.Distance(on.Rest, upper.At) < armLong * SlideByShoulder;
                unsafe {
                    var pose = Pose(pickSelf, out _);
                    if(handsOwn[1 - stroke.Side] is { Releasing: false } held && held.Actor == pickSelf && pose != null && SkinPointNow(BodyFor(pickSelf), pose, strokedSkin, on, out heldFrom, out _))
                        (armHeld, heldReach) = (1 - stroke.Side, armLong * SlideOntoHeld);
                }
                // (from the shoulder only: off the ribs a hanging arm's a hop through the air, however near)
                if(on.Rest.Y > upper.At.Y - armLong * SlideOffBelow) {
                    armAhead = 1 - stroke.Side;
                    armFrom = upper.At;
                    armReach = armLong * SlideOntoArm - Vector3.Distance(on.Rest, upper.At);
                }
            }
        }
        foreach(var who in actors) {
            if(!near.Has(who)) continue;
            RequestSkin(who);
            if(!skins.TryGetValue(who, out var cloud) || !cloud.Done || !Root(who, out var at, out var turn, out var scale)) continue;
            // (nowhere near the mouse: not looked at at all - every one of their skin points worked out and put on the
            // screen, for everyone in reach, was most of what a held grab key cost in a crowd. All of a body's within
            // this far of its hips, whatever its pose; hips or that edge off the screen - a close-up: looked at as ever)
            // (off the screen altogether - behind the camera, or out to the side: none of their body's main bones on it -
            // not looked at)
            if(who != pickSelf && !BodyOnScreen(who, at, turn, scale)) continue;
            if(ModelPoint(who, BodyFor(who), "j_kosi", out var hipsModel)) {
                var hips = at + Vector3.Transform(hipsModel * scale, turn);
                var around = 1.7f * MathF.Max(scale.Y, 0.3f);
                var sideways = SafeNormal(Vector3.Cross(SafeNormal(hips - camera, Vector3.UnitZ), Vector3.UnitY), Vector3.UnitX);
                if(projection.TryProject(hips, out var hipsScreen) && projection.TryProject(hips + sideways * around, out var edgeScreen) &&
                   Vector2.Distance(mouse, hipsScreen) > Vector2.Distance(hipsScreen, edgeScreen) + wide + cell * 2) continue;
            }
            // (and of the one under the mouse, only the skin round the bones that are near it: each bone on the screen
            // with how far its skin reaches from it - the rest of the body's points not worked out at all)
            if(cloud.Patches == null) MakePatches(cloud);
            // (its working lists kept with the skin - one skin per character - and only cleared: not made anew each frame)
            var state = cloud.PickScratch;
            if(state == null || state.Known.Length != cloud.BoneNames.Count || state.Near.Length != cloud.Patches!.Length)
                cloud.PickScratch = state = new PickState(cloud.BoneNames.Count, cloud.Patches!.Length);
            else { Array.Clear(state.Known); Array.Clear(state.Near); }
            float front;
            using(Time("pick: bones")) front = PickBonesNear(who, cloud, at, turn, scale, mouse, camera, wide + cell * 2, state, projection);
            // (someone else's hands, to hold them: not by their bones' skin - looked at whatever)
            if(HoldsHandsWith(who) && SelfActor() is { } holder && who != holder.Address) front = 0;
            if(front == float.MaxValue) continue;
            pickBodies.Add((who, cloud, at, turn, scale, front, state, null));
        }
        pickBodies.Sort((a, b) => a.Front.CompareTo(b.Front));
        foreach(var (who, cloud, at, turn, scale, front, state, _) in pickBodies) {
            // (all this one could have is behind the skin found right under the cursor already: not it - skin in front a
            // little way off the cursor doesn't rule out the one under it)
            if(front > nearestUnder + 0.05f) break;
            var firstCandidate = pickCandidates.Count;
            pickBodiesSeen++;
            pickPatchesAll += state.Near.Length;
            foreach(var isNear in state.Near) if(isNear) pickPatchesNear++;
            bool any;
            using(Time("pick: skin")) any = PickSkin(who, cloud, state, pickScratch);
            if(!any) continue;
            pickPointsSeen += pickScratch.Count;
            using var onScreen = Time("pick: on screen");
            // (your own arm and hand: not there to that hand's own button - what's under it is, so the same hand can be put
            // again where it already lies, and never takes itself. Hanging idle in front of the spot too: the press went to
            // that arm, which its own hand can't hold, and nothing was grabbed. To the other hand's button, and with none
            // pressed, it's there: your other hand can take it. It was gone to both)
            var ownBody = who == pickSelf;
            // (/slappy hand demo: an upright wall through the hips, turned to the camera - only the skin on the camera's side)
            var wallOn = false;
            Vector3 wallAt = default, wallWay = default;
            if(handDemoPick >= 2) wallOn = HandDemoWall(who, at, turn, scale, camera, out wallAt, out wallWay, out _, out _);
            for(var i = 0; i < pickScratch.Count; i++) {
                var (model, point) = pickScratch[i];
                var partKind = point.Kind;
                if(!ownBody && point.ArmEnd) continue;   // (someone else's hands: PickHands)
                if(ownBody && (pickHand >= 0 || stroking) && ArmOrHandSide(point.PartBone) is var limb and >= 0 &&
                    (limb == pickHand || (stroking && limb != strokedArm && !(limb == armAhead && Vector3.Distance(point.Rest, armFrom) < armReach) &&
                     !(limb == armHeld && Vector3.Distance(model, heldFrom) < heldReach)))) continue;
                // (nor their ears or tail to a hand sliding over the rest of them: it goes on under one, instead of stopping there)
                if(slidesFree && who == press!.Target.Actor && partKind is ZoneKind.Ears or ZoneKind.Tail) continue;
                // (put on the screen once: near the mouse or not at all)
                var world = at + Vector3.Transform(model * scale, turn);
                if(!projection.TryProject(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide + cell * 2) continue;
                var depth = Vector3.Distance(camera, world);
                if(focal == 0 && projection.TryProject(world + SafeNormal(Vector3.Cross(world - camera, Vector3.UnitY), Vector3.UnitX) * 0.1f, out var aside))
                    focal = MathF.Max(Vector2.Distance(aside, screen) * 10 * depth, 1e-3f);
                // (every point near the mouse covers what's behind it - pickable or not)
                Cover(screen, depth);
                if(distance >= wide) continue;
                // (skin facing away from the camera - the body's far side: never under the mouse. Up close the near side's
                // points are far apart on the screen: none right by the cursor to cover a far one that is, and a hand
                // slid over the tummy jumped to the back. Not the thin parts - hair, ears, a tail are seen from both sides)
                // (the wall's for the torso: your own arms hang a little behind it, seen from the front, and couldn't be picked at all)
                if(wallOn && Vector3.Dot(world - wallAt, wallWay) < -0.02f * MathF.Max(scale.Y, 0.3f) && !(ownBody && ArmOrHandSide(point.PartBone) >= 0)) continue;
                if(handDemoPick is 0 or 3 && partKind is not (ZoneKind.Hair or ZoneKind.Ears or ZoneKind.Tail) && point.Area != TouchArea.Hair) {
                    var facingModel = PickFacing(point, state);
                    if(facingModel != Vector3.Zero &&
                       Vector3.Dot(SafeNormal(Vector3.Transform(facingModel, turn), Vector3.Zero), SafeNormal(camera - world, Vector3.Zero)) < -0.15f) continue;
                }
                // (a kiss: anywhere on the skin - the face, the belly, all of it; a hand: only the parts and the touch zones)
                if(!pickNoHair) {
                    var touch = config.UseHands && (ZoneDef.Touchable(partKind) || (stroking && who == press!.Target.Actor && ZoneDef.GlidesOver(partKind) && config.ZoneOn(partKind)));
                    // (the hair: its locks taken anywhere on it - hands or not)
                    var hairLock = point.Area == TouchArea.Hair && config.ZoneOn(ZoneKind.Hair);
                    if(!touch && !hairLock && (partKind is ZoneKind.Body or ZoneKind.Skin || !config.ZoneOn(partKind))) continue;
                    // (anywhere on the skin a hand can rest - the arms, the face, the hands, all of it; the belly's its own part)
                    if(partKind == ZoneKind.Belly) continue;
                }
                nearestDepth = MathF.Min(nearestDepth, depth);
                pickCandidates.Add((who, point, -1, depth, distance, screen));
            }
            // someone else's hands: picked too - grabbed at the wrist (holding hands is the hold hands key's only)
            if(SelfActor() is { } me && who != me.Address) PickHands(who, cloud, at, turn, scale, mouse, camera, wide, ref nearestDepth);
            for(var c = firstCandidate; c < pickCandidates.Count; c++)
                if(pickCandidates[c].Distance < under) nearestUnder = MathF.Min(nearestUnder, pickCandidates[c].Depth);
        }
        // (hands: they cover what's behind them too)
        foreach(var c in pickCandidates) if(c.V == null) Cover(c.Screen, c.Depth);
        // hidden: nearer skin a little in front of it right there (its square or the ones round it) - by more than a
        // finger's thickness, as two sides of a part are
        // (the body's far side: as far round as the near side's points are apart on the screen - up close that's many squares,
        // and the back showed through the gaps in the belly)
        bool Hidden(Vector2 screen, float depth, float behind = PickHiddenBehind) {
            var kx = (int)MathF.Floor(screen.X / cell);
            var ky = (int)MathF.Floor(screen.Y / cell);
            var span = behind >= PickThroughBody && focal > 0 && coverNearest < float.MaxValue
                ? Math.Clamp((int)MathF.Ceiling(focal * PickPointGap / MathF.Max(coverNearest, 0.05f) / cell), 1, PickCoverSpan) : 1;
            for(var dx = -span; dx <= span; dx++)
                for(var dy = -span; dy <= span; dy++)
                    if(pickDepths.TryGetValue((kx + dx, ky + dy), out var front) && front < depth - behind &&
                       (dx * dx + dy * dy <= 2 || MathF.Sqrt(dx * dx + dy * dy) * cell <= focal * PickPointGap / front + cell)) return true;
            return false;
        }
        // (facing away from you: the far side of a body, seen through a gap between the near side's points - up close those are wide
        // apart, and a hand rubbing the belly went round to the back. Looked at only for one that'd be picked)
        bool Faces(nint who, SkinVertex? v) {
            if(v == null || v.TwoSided || !skins.TryGetValue(who, out var cloud) || !Root(who, out var at, out var turn, out var scale)) return true;
            unsafe {
                var pose = Pose(who, out _);
                if(pose == null || !SkinPointNow(BodyFor(who), pose, cloud, v, out var model, out var normal) || normal == Vector3.Zero) return true;
                return Vector3.Dot(Vector3.Transform(normal, turn), SafeNormal(camera - (at + Vector3.Transform(model * scale, turn)), Vector3.Zero)) > PickFacesAway;
            }
        }
        (nint Who, SkinVertex? V, int HandSide)? pick = null;
        // right under the cursor: the nearest to the camera of the skin there - what you see at that spot (not the most
        // forward skin anywhere round it: your own shoulder, an arm in front, a breast's tip a few cm off took the pick)
        // - but not one the whole body's in front of right by it (the far side, where the near side has no point this close)
        var bestDepth = float.MaxValue;
        foreach(var (who, v, handSide, depth, distance, screen) in pickCandidates)
            if(distance < under && depth < bestDepth && !Hidden(screen, depth, PickThroughBody) && Faces(who, v)) { bestDepth = depth; pick = (who, v, handSide); }
        // none that close: of the skin near it, the front layer's nearest to the mouse
        var bestDistance = float.MaxValue;
        if(pick == null)
            foreach(var (who, v, handSide, depth, distance, screen) in pickCandidates)
                if(depth <= nearestDepth + 0.035f && distance < bestDistance && !Hidden(screen, depth) && Faces(who, v)) { bestDistance = distance; pick = (who, v, handSide); }
        // (all of them hidden - something just in front of every one: the nearest to the camera, as before - but not one
        // the whole body's in front of: the breasts from behind aren't under the mouse on the back)
        if(pick == null)
            foreach(var (who, v, handSide, depth, distance, screen) in pickCandidates)
                if(depth <= nearestDepth + 0.035f && distance < bestDistance && !Hidden(screen, depth, PickThroughBody) && Faces(who, v)) { bestDistance = distance; pick = (who, v, handSide); }
        if(pick is not { } found) {
            // (nothing there but the arm whose shoulder it came over, your chest in front of the way down it: that arm)
            if(!stroking || strokedArm >= 0 || !press!.ByShoulder) return false;
            press.Arm = 1 - press.Touch!.Side;
            if(MeshPick96(mouse, camera, actors, out actor, out kind, out side, out vertex)) return true;
            press.Arm = -1;
            return false;
        }
        actor = found.Who;
        if(found.V == null) { kind = ZoneKind.Hand; side = found.HandSide; return true; }
        kind = found.V.Kind;
        vertex = found.V.Index;
        var bone = found.V.PartBone;
        side = bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
        return true;
    }

    /// <summary>Whether a point's no skin to a hand on that spot: the end of an arm the spot isn't on (your hand hanging by your thigh, your
    /// other one resting next to it).</summary>
    private static bool ArmApart(SkinVertex v, SkinVertex? spot) => v.ArmEnd && (spot == null || ArmOrHandSide(spot.PartBone) != ArmOrHandSide(v.PartBone));

    /// <summary>Which of these points have another of their part close behind them that faces the other way (in front of it, it's the
    /// other side of a fold): their own facing can't tell which of the two is the outside.</summary>
    private static void MarkLined(List<SkinVertex> marked, int from, List<SkinVertex> all) {
        const float behind = 0.006f;
        var cubes = new Dictionary<long, List<SkinVertex>>();
        foreach(var v in all) {
            var key = CubeKey(v.Rest, behind);
            if(!cubes.TryGetValue(key, out var there)) cubes[key] = there = new List<SkinVertex>();
            there.Add(v);
        }
        for(var i = from; i < marked.Count; i++) {
            var v = marked[i];
            for(var n = 0; n < 27 && !v.Lined; n++) {
                var beside = v.Rest + new Vector3(n % 3 - 1, n / 3 % 3 - 1, n / 9 - 1) * behind;
                if(!cubes.TryGetValue(CubeKey(beside, behind), out var there)) continue;
                foreach(var other in there) {
                    var to = other.Rest - v.Rest;
                    if(to.LengthSquared() > behind * behind || Vector3.Dot(other.RestNormal, v.RestNormal) > -0.5f || Vector3.Dot(to, v.RestNormal) > 0.0005f) continue;
                    v.Lined = true;
                    break;
                }
            }
        }
    }

    /// <summary>A nail material (long nails, claws): on the finger, but not its skin.</summary>
    private static bool IsNailMaterial96(string material) {
        var name = System.IO.Path.GetFileName(material).ToLowerInvariant();
        return name.Contains("nail") || name.Contains("tsume") || name.Contains("claw") || name.Contains("-mani") || name.Contains("_mani");
    }
}
