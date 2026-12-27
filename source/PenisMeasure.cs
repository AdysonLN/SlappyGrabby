using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

namespace GrabbySlappy;

// How thick the penis really is: read from the character's own models (the body mod Penumbra gives them) - the
// vertices weighted to the shaft bones, and how far they sit from the shaft's middle line. Done once per outfit
// (in the background), kept over a redraw in the same one; the hand's tube uses it, grown live with the bones' scale (Customize+, height).
internal static class PenisMeasure {
    // (Number: whose. Content: of what they wore, 0: not all of it could be read)
    private static readonly Dictionary<nint, (WornLooks.Generation Draw, float Radius, bool Shown, uint Number, ulong Content)> measuredFrom =
        ByAddress.Map<(WornLooks.Generation, float, bool, uint, ulong)>();
    private static readonly Dictionary<nint, long> penisAskedAt = ByAddress.Map<long>();
    internal static readonly Dictionary<nint, (uint Number, long Asked)> measuring = new(Presence.ListSize);
    private static Reading? reading;
    internal static string measureNote = string.Empty;

    private readonly record struct Size(float Radius, bool Shown, string Note) {
        internal bool Incomplete { get; init; }   // (a model's file is there but couldn't be opened)
    }
    private sealed class Reading(SkinDraw draw, ModPaths.Source collection, Task<Size?> work) {
        private bool checkedCollection;

        internal void Check() {
            if(checkedCollection || !work.IsCompleted) return;
            if(draw.Collection() != collection) draw.Look.Invalidate();
            checkedCollection = true;
        }

        // Only the frame can finish the request, never the old worker.
        internal bool Publish() {
            if(!draw.Current()) return true;
            if(!checkedCollection) return false;
            if(work.IsCompletedSuccessfully) {
                if(work.Result is not { } size) { draw.Look.Invalidate(); return true; }
                measuredFrom[draw.Actor] = (draw.Look, size.Radius, size.Shown, draw.Number, size.Incomplete ? 0 : draw.Look.Version.Content);
                measureNote = size.Note;
                if(size.Incomplete) draw.Look.Incomplete(Environment.TickCount64);
            }
            measuring.Remove(draw.Actor);
            return true;
        }
    }

    /// <summary>The measured radius for that character, if it has been measured (0 = not yet / nothing found). Its whole body
    /// measured (MeasuredParts.cs): its shaft's from there.</summary>
    internal static float MeasuredRadius(nint actor) {
        if(MeasuredShaft(actor, true) is { Radius: >= 0.004f and <= 0.1f } shaft) return shaft.Radius;   // (a big body's is over 5 cm, and it's no guess)
        return Measured(actor) is { } size ? size.Radius : 0;
    }

    /// <summary>What was measured of them. Drawn anew: the last until it's known what they wear, and after that if it's the same.</summary>
    private static (float Radius, bool Shown)? Measured(nint actor) {
        if(!measuredFrom.TryGetValue(actor, out var size)) return null;
        var draw = Outfits.Known(actor);
        var worn = draw?.Version.Content ?? 0;
        return draw == size.Draw || size.Content != 0 && size.Number != 0 && size.Number == Presence.Number(actor) && (worn == 0 || worn == size.Content)
            ? (size.Radius, size.Shown) : null;
    }

    internal static void ForgetMeasurements() {
        reading = null;
        measuring.Clear();
        measuredFrom.Clear();
        penisAskedAt.Clear();
        measureNote = string.Empty;
    }

    /// <summary>Whether this one has a penis drawn: false with no shaft bones (or scaled away), else as their models have
    /// it. Null: being measured still.</summary>
    internal static bool? PenisShown(nint actor) {
        if(actor == 0 || !DpsChain(actor, out _)) return false;
        // (asked often - a second apart is enough to see an outfit change: the signature goes over every model)
        var now = Environment.TickCount64;
        if(!penisAskedAt.TryGetValue(actor, out var at) || now - at >= 1000) { penisAskedAt[actor] = now; RequestMeasure(actor); }
        if(MeasuredShaft(actor, false) != null) return true;
        return Measured(actor)?.Shown;
    }

    // Called in the bone update too. The UI frame takes the request with the others for this outfit.
    internal static void RequestMeasure(nint actor) {
        if(Presence.Has(actor)) measuring[actor] = (Presence.Number(actor), Environment.TickCount64);
    }

    internal static void CheckShaftCollection() => reading?.Check();

    internal static void UpdateShaftMeasures() {
        if(Background.Stopping.IsCancellationRequested) { ForgetMeasurements(); return; }
        if(reading != null && !reading.Publish()) return;
        reading = null;
        foreach(var (actor, asked) in measuring) {
            if(!Presence.Has(actor) || Presence.Number(actor) != asked.Number || Environment.TickCount64 - asked.Asked >= 10_000) {
                measuring.Remove(actor);
                continue;
            }
            try {
                if(Worn(actor) == null) continue;
                if(Outfits.Known(actor) is { Version.Draw: not 0 } look && (!measuredFrom.TryGetValue(actor, out var old) || old.Draw != look)) {
                    if(Outfits.ForShaft(actor, look) is not { } worn) continue;
                    if(Measured(actor) != null) measuredFrom[actor] = old with { Draw = look };
                    else if((reading = Begin(actor, look, worn.Input, worn.Outfit, worn.Collection, worn.Reader)) != null) return;
                }
            } catch(Exception ex) { Log.Warning(ex, "Couldn't start measuring."); }
            measuring.Remove(actor);
        }
    }

    private static unsafe Reading? Begin(nint actor, WornLooks.Generation look, Ape.OutfitInput input, Ape.Outfit? outfit,
        ModPaths.Source collection, Ape.BodyReader reader) {
        var obj = ObjectAt(actor);
        if(obj == null) return null;
        var draw = new SkinDraw(actor, Presence.Number(actor), obj->ObjectIndex, (nint)obj->DrawObject, look);
        if(!draw.Current()) return null;
        // Keep the main skeleton's own rest axes, as before, even when the outfit is bound to another race.
        var pose = Pose(actor, out _);
        if(pose == null) return null;
        var rig = Skeletons.Of(pose);
        var chains = new List<(string[] Names, Vector3[] Points)>();
        var zone = Array.Find(ZoneDef.All, z => z.Kind == ZoneKind.Penis);
        foreach(var chain in zone?.Chains ?? Array.Empty<string[]>()) {
            var points = new List<Vector3>();
            var names = new List<string>();
            foreach(var bone in chain) {
                if(!rig.Names.TryGetValue(bone, out var index)) break;
                points.Add(rig.Rest[index].Model.At);
                names.Add(bone);
            }
            if(points.Count >= 2) chains.Add((names.ToArray(), points.ToArray()));
        }
        if(chains.Count == 0) return null;
        var revision = look.Version.Files;
        return new(draw, collection, Background.Run<Size?>("measuring", _ => {
            var files = FilesOf(input);
            if(files.Revision != revision) return null;
            var size = Measure(reader, input, outfit, chains);
            return files.Still() ? size : null;
        }));
    }

    private static Size Measure(Ape.BodyReader reader, Ape.OutfitInput input, Ape.Outfit? outfit, List<(string[] Names, Vector3[] Points)> chains) {
        try {
            var distances = new List<float>();
            var groups = new Dictionary<string, List<Vector3>>();
            int loaded = 0, withBones = 0, meshesUsing = 0, vertexCount = 0;
            var seenShaftNames = new HashSet<string>();
            string firstProblem = string.Empty;
            var shaft = new Dictionary<string, (Vector3 From, Vector3 To)>();
            foreach(var (names, points) in chains)
                for(var i = 0; i < names.Length; i++) {
                    // each bone's piece of the shaft: to the next bone (the last one: on as far again)
                    var to = i + 1 < points.Length ? points[i + 1] : points[i] + (points[i] - points[i - 1]);
                    shaft[names[i]] = (points[i], to);
                }
            var files = 0;
            var incomplete = false;
            for(var s = 0; s < input.Slots.Length; s++) {
                var worn = input.Slots[s].Model;
                if(worn.Hidden) continue;
                files++;
                var file = worn.File;
                var bound = outfit == null ? default : outfit.Slots.Span[s];
                Ape.DecodedModel mdl;
                try {
                    if((outfit == null ? reader.OpenModel(file) : bound.Model) is not { } read) {
                        incomplete |= OnDisk(file);
                        Log.Warning($"[measure] couldn't find {file}");
                        if(firstProblem.Length == 0) firstProblem = $"not found: {file}";
                        continue;
                    }
                    mdl = read;
                } catch(Exception ex) {
                    incomplete |= OnDisk(file);
                    Log.Warning($"[measure] couldn't read {file}: {new OurText(ex.GetType().Name)}: {ex}");
                    if(firstProblem.Length == 0) firstProblem = $"{Path.GetFileName(file)}: {ex.GetType().Name}: {ex.Message}";
                    continue;
                }
                loaded++;
                var hasShaft = false;
                var bones = mdl.AllBones.Span;
                foreach(var boneName in bones) if(shaft.ContainsKey(boneName)) { hasShaft = true; seenShaftNames.Add(boneName); }
                if(hasShaft) withBones++;
                Log.Information($"[measure] {file}: v{mdl.Version:X}, {bones.Length} bones, shaft bones: {hasShaft}, meshes {mdl.Meshes.Length}");
                if(!hasShaft) continue;
                for(var m = 0; m < mdl.Meshes.Length; m++) {
                    var mesh = mdl.Meshes.Span[m];
                    if(mesh.Slots == 0) continue;
                    var palette = mesh.Palette.Span;
                    var uses = false;
                    foreach(var bone in palette) if(bone < bones.Length && shaft.ContainsKey(bones[bone])) { uses = true; break; }
                    if(!uses) continue;
                    var shown = outfit == null ? mesh.View(new Ape.ModelMask(worn.Attributes, worn.Shapes)) : bound.Meshes.Span[m].Drawn;
                    if(shown.Hidden) continue;
                    meshesUsing++;
                    // The view says which points. The file gives their positions and weights before binding.
                    foreach(var index in shown.OriginalVertices.Span) {
                        vertexCount++;
                        var vertex = new SkinMesh.FileVertex(mesh, index);
                        var weights = vertex.Shares;
                        var best = 0;
                        for(var k = 1; k < weights.Length; k++) if(weights[k] > weights[best]) best = k;
                        if(weights[best] < 128) continue;   // (half of 255)
                        var boneSlot = vertex.Indices[best];
                        if(boneSlot >= palette.Length || palette[boneSlot] >= bones.Length) continue;
                        var boneKey = bones[palette[boneSlot]];
                        if(!shaft.ContainsKey(boneKey)) continue;
                        if(!groups.TryGetValue(boneKey, out var group)) groups[boneKey] = group = new List<Vector3>();
                        group.Add(vertex.Position);
                    }
                }
            }
            // each bone's points: how far they sit from their own middle line (along the bone) - so a model that sits a bit
            // off the skeleton (other race, body mod) still measures right
            foreach(var (boneKey, group) in groups) {
                if(group.Count < 8) continue;
                var piece = shaft[boneKey];
                var along = piece.To - piece.From;
                if(along.LengthSquared() < 1e-10f) continue;
                along = Vector3.Normalize(along);
                var middle = Vector3.Zero;
                foreach(var q in group) middle += q;
                middle /= group.Count;
                foreach(var q in group) {
                    var d = q - middle;
                    distances.Add((d - along * Vector3.Dot(d, along)).Length());
                }
            }
            // A failed read still leaves the thickness setting in use. All slots hidden is a definite no.
            var onShaft = 0;
            foreach(var group in groups.Values) onShaft += group.Count;
            var visible = onShaft >= 20 || files > 0 && loaded == 0;
            Log.Information($"[measure] files {files}, loaded {loaded}, with shaft bones {withBones} ({string.Join(",", seenShaftNames)}), meshes using them {meshesUsing}, their vertices {vertexCount}, on the shaft bones {onShaft}, on the shaft {distances.Count} - penis shown: {visible}");
            if(distances.Count < 20) {
                return new(0, visible, $"No penis found: {files} models, {loaded} read, {withBones} with shaft bones, {meshesUsing} meshes on them, {distances.Count} points - using the thickness setting." + (firstProblem.Length > 0 ? $"\nFirst problem: {firstProblem}" : string.Empty)) { Incomplete = incomplete };
            }
            distances.Sort();
            // the shaft's surface: most of its points sit about this far out (the middle of them; the head flares wider)
            var radius = distances[distances.Count / 2];
            if(radius < 0.004f || radius > 0.05f) {
                Log.Information($"[measure] unlikely radius {radius:0.000}");
                return new(0, visible, $"Measured {radius * 200:0.0} cm thick, which can't be right - using the thickness setting.") { Incomplete = incomplete };
            }
            Log.Information($"[measure] radius {radius:0.000} from {distances.Count} vertices.");
            return new(radius, visible, $"Measured from the model: {radius * 200:0.0} cm thick ({distances.Count} points).") { Incomplete = incomplete };
        } catch(Exception ex) {
            Log.Warning(ex, "Measuring the penis failed.");
            return new(0, true, "Couldn't read the model - using the thickness setting.");
        }
    }
}
