using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace GrabbySlappy;

/// <summary>Of the skin near the mouse, the nearest point on the front layer across all the bodies.</summary>
internal sealed class SkinSpotPicker(CreatureSkins creatures, SkinSpotPicker.Points skinPoints) {
    internal delegate bool Points(nint actor, SkinCloud cloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> output,
        ZoneKind? only = null, ZoneKind? also = null, List<SkinVertex>? which = null, Func<SkinVertex, bool>? keep = null);

    /// <summary>Surface category being picked for leash attachment: character body, nipple clamps, or minion.</summary>
    internal enum Part { Body, Clamps, Minion }
    internal readonly record struct Hit(nint Actor, LeashLine? Line, Vector2 Dot, Vector3 Rest, SkinCloud? Cloud, SkinVertex? Vertex);
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> points = new();
    private readonly List<SkinVertex> which = new();
    private readonly List<(Vector3 World, Vector3 Normal, int Index)> minion = new();
    // One grid per reading of the skin. A change of outfit takes the old grid away with it.
    private readonly ConditionalWeakTable<SkinCloud, PosedSkin> bodies = new(), clamps = new();
    private readonly ConditionalWeakTable<CreatureCloud, PosedSkin> pets = new();
    private readonly List<(Vector3 World, int Index, Vector2 Dot)> nearby = new();
    private readonly List<(Hit Hit, float Depth, float Distance, long Order)> candidates = new();
    private Vector2 mouse;
    private Vector3 camera;
    private float radius, layer, nearest;

    private static bool ClipPoint(SkinVertex v) => v.Kind != ZoneKind.Hand;

    internal Hit? Pick(Part part, List<(nint Actor, LeashLine? Line)> targets, LeashLine? dragging, Vector2 mouse, Vector3 camera, float scale) {
        Begin(part, mouse, camera, scale);
        if(targets.Count == 0 || !ScreenProjection.TryGet(out var view)) return null;
        for(var target = 0; target < targets.Count; target++) {
            var (actor, line) = targets[target];
            var order = (long)target << 32;   // (ties go by line, then point, whatever order the grid gave them in)
            if(part == Part.Minion) {
                if(creatures.CreatureSkin(actor) is not { } pet) continue;
                var skin = pets.GetValue(pet, static p => new PosedSkin(p));
                if(!skin.UnderMouse(actor, view, mouse, radius)) continue;
                if(skin.Grid.Empty) {
                    if(!creatures.CreaturePointsNow(actor, pet, minion)) continue;
                    skin.Grid.Reserve(minion.Count);
                    foreach(var (world, _, index) in minion) skin.Grid.Add(world, index);
                }
                skin.Grid.Near(view, mouse, radius, nearby);
                foreach(var (world, index, dot) in nearby)
                    Offer(actor, line, world, dot, pet.Points[index].Spot, null, null, order + index);
                continue;
            }
            // A body clip searches only its own line. Clamps and minions can be hidden behind another line.
            if(part == Part.Body && dragging != null && line != dragging) continue;
            if(part == Part.Body || line == null) {
                if(BodyUnderMouse(actor, mouse) > (part == Part.Body ? 1.6f : 1.5f)) continue;
            }
            RequestSkin(actor);
            if(Skin(actor) is not { } cloud) continue;
            var human = part == Part.Clamps ? clamps.GetValue(cloud, static c => new PosedSkin(c, Part.Clamps))
                : bodies.GetValue(cloud, static c => new PosedSkin(c, Part.Body));
            if(!human.UnderMouse(actor, view, mouse, radius)) continue;
            if(human.Grid.Empty) {
                if(!skinPoints(actor, cloud, points, only: part == Part.Clamps ? ZoneKind.Breasts : null, which: which,
                    keep: part == Part.Body ? ClipPoint : null)) continue;
                human.Grid.Reserve(points.Count);
                for(var i = 0; i < points.Count; i++) human.Grid.Add(human.World(points[i].Model), which[i].Index);
                which.Clear();
            }
            human.Grid.Near(view, mouse, radius, nearby);
            foreach(var (world, index, dot) in nearby) {
                var vertex = cloud.Vertices[index];
                Offer(actor, line, world, dot, vertex.WireRest, cloud, vertex, order + index);
            }
        }
        return Best(dragging);
    }

    private void Begin(Part part, Vector2 mouse, Vector3 camera, float scale) {
        this.mouse = mouse;
        this.camera = camera;
        radius = (part == Part.Clamps ? 40 : 30) * scale;
        layer = part == Part.Minion ? 0.03f : 0.035f;
        nearest = float.MaxValue;
        candidates.Clear();
    }

    private void Offer(nint actor, LeashLine? line, Vector3 world, Vector2 dot, Vector3 rest, SkinCloud? cloud, SkinVertex? vertex, long order) {
        var distance = Vector2.Distance(mouse, dot);
        if(distance >= radius) return;
        var depth = Vector3.Distance(camera, world);
        nearest = MathF.Min(nearest, depth);
        candidates.Add((new(actor, line, dot, rest, cloud, vertex), depth, distance, order));
    }

    private Hit? Best(LeashLine? dragging) {
        Hit? pick = null;
        var best = float.MaxValue;
        var first = long.MaxValue;
        foreach(var c in candidates)
            if(c.Depth <= nearest + layer && (c.Distance < best || c.Distance == best && c.Order < first)) {
                best = c.Distance; first = c.Order; pick = c.Hit;
            }
        candidates.Clear();   // (don't keep a skin past the pick)
        return dragging == null || pick?.Line == dragging ? pick : null;
    }

    private readonly record struct Transform(Vector3 At, Quaternion Turn, Vector3 Scale) {
        internal Vector3 World(Vector3 model) => At + Vector3.Transform(model * Scale, Turn);

        internal bool NearBox(ScreenProjection view, Vector3 low, Vector3 high, Vector2 mouse, float radius) {
            Vector2 min = new(float.MaxValue), max = new(float.MinValue);
            var inFront = 0;
            for(var i = 0; i < 8; i++) {
                var corner = new Vector3((i & 1) == 0 ? low.X : high.X, (i & 2) == 0 ? low.Y : high.Y, (i & 4) == 0 ? low.Z : high.Z);
                if(!view.TryProject(World(corner), out var dot, out _)) continue;
                inFront++;
                min = Vector2.Min(min, dot);
                max = Vector2.Max(max, dot);
            }
            if(inFront < 8) return inFront > 0;   // (across the camera: its corners can't tell us how far the box goes)
            return mouse.X + radius >= min.X && mouse.Y + radius >= min.Y && mouse.X - radius <= max.X && mouse.Y - radius <= max.Y;
        }
    }

    private sealed class PosedSkin(List<string> bones, Part part) {
        private readonly Transform?[] previous = new Transform?[bones.Count];
        private readonly Vector3[] reach = new Vector3[bones.Count];
        private Transform root;
        internal Grid Grid { get; } = new();
        internal Vector3 World(Vector3 model) => root.World(model);

        // A minion or an attached clamp needn't be inside the human body outline. Bound the points by
        // all the bones that move them: a blend lies between the places its bones would put it.
        internal PosedSkin(CreatureCloud pet) : this(pet.Bones, Part.Minion) {
            Array.Fill(reach, -Vector3.One);
            foreach(var point in pet.Points) Include(point.Spot, point.Bones, pet.Rest);
        }

        internal PosedSkin(SkinCloud cloud, Part which) : this(cloud.BoneNames, which) {
            Array.Fill(reach, -Vector3.One);
            foreach(var v in cloud.Vertices) {
                if(which == Part.Clamps) {
                    if(v.Kind == ZoneKind.Breasts) Include(v.Rest, v.Bones, cloud.Rest);
                } else if(ClipPoint(v)) {
                    // BodyUnderMouse did the outline. Just mark which bones can move a clip.
                    foreach(var b in v.Bones) reach[b] = Vector3.Zero;
                }
            }
        }

        private void Include(Vector3 spot, int[] links, Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)> rest) {
            foreach(var b in links) {
                if(!rest.TryGetValue(bones[b], out var bone)) continue;
                var local = Vector3.Transform(spot - bone.At, Quaternion.Inverse(bone.Turn));
                reach[b] = Vector3.Max(reach[b], Vector3.Abs(local) / Vector3.Max(bone.Scale, new Vector3(1e-4f)));
            }
        }

        internal unsafe bool UnderMouse(nint actor, ScreenProjection view, Vector2 mouse, float radius) {
            PoseView pose;
            Transform now;
            if(part == Part.Minion) {
                pose = MinionPose(actor, out var skeleton);
                if(pose.None || skeleton == null) return false;
                var t = skeleton->Transform;
                now = new((Vector3)t.Position, t.Rotation, (Vector3)t.Scale);
            } else {
                pose = Pose(actor, out _);
                if(pose.None || !Root(actor, out var at, out var turn, out var scale)) return false;
                now = new(at, turn, scale);
            }
            var moved = root != now;
            root = now;
            var names = Skeletons.Of(pose).Names;
            Vector3 low = new(float.MaxValue), high = new(float.MinValue);
            for(var b = 0; b < bones.Count; b++) {
                if(reach[b].X < 0) continue;
                var from = pose.Live;
                Transform? bone = null;
                if((names.TryGetValue(bones[b], out var index) || part != Part.Minion && CachedAnyBone(actor, bones[b], out from, out index))
                    && from != null && PeekModel(from, index, out var model) && (part == Part.Minion || float.IsFinite(model.Rotation.W)))
                    bone = new Transform(ToVector(model.Translation), TurnOf(model), ToVector(model.Scale));
                if(previous[b] != bone) { previous[b] = bone; moved = true; }
                if(part == Part.Body || bone is not { } current) continue;
                var size = reach[b] * current.Scale;
                var half = Vector3.Abs(Vector3.Transform(Vector3.UnitX * size.X, current.Turn))
                    + Vector3.Abs(Vector3.Transform(Vector3.UnitY * size.Y, current.Turn))
                    + Vector3.Abs(Vector3.Transform(Vector3.UnitZ * size.Z, current.Turn));
                low = Vector3.Min(low, current.At - half);
                high = Vector3.Max(high, current.At + half);
            }
            if(moved) Grid.Clear();   // (even when it moved away and isn't under the mouse any more)
            return part == Part.Body || low.X <= high.X && root.NearBox(view, low, high, mouse, radius);
        }
    }

    private sealed class Grid {
        private const int Cell = 64;
        private readonly List<(Vector3 World, int Index, Vector2 Dot, int Next)> points = new();
        private ScreenProjection? projected;
        private int columns, rows;
        private int[] heads = [];

        internal bool Empty => points.Count == 0;
        internal void Clear() { points.Clear(); projected = null; }
        internal void Reserve(int count) => points.EnsureCapacity(count);
        internal void Add(Vector3 world, int index) => points.Add((world, index, default, 0));

        // The camera can move without the skin moving. Keep even the points it didn't see last time.
        private void Project(ScreenProjection view) {
            columns = (int)MathF.Ceiling(view.HalfSize.X * 2 / Cell);
            rows = (int)MathF.Ceiling(view.HalfSize.Y * 2 / Cell);
            if(heads.Length < columns * rows) heads = new int[columns * rows];
            else Array.Clear(heads);
            var all = CollectionsMarshal.AsSpan(points);
            for(var i = 0; i < all.Length; i++) {
                ref var point = ref all[i];
                if(!view.TryProject(point.World, out point.Dot)) continue;
                var cell = (point.Dot - view.Origin) / Cell;
                ref var head = ref heads[(int)cell.Y * columns + (int)cell.X];
                point.Next = head;
                head = i + 1;   // (0 ends the list)
            }
            projected = view;
        }

        internal void Near(ScreenProjection view, Vector2 mouse, float radius, List<(Vector3 World, int Index, Vector2 Dot)> found) {
            if(projected != view) Project(view);
            found.Clear();
            var at = mouse - view.Origin;
            var low = Vector2.Max(Vector2.Zero, (at - new Vector2(radius)) / Cell);
            var high = Vector2.Min(new Vector2(columns - 1, rows - 1), (at + new Vector2(radius)) / Cell);
            if(low.X >= columns || low.Y >= rows || high.X < 0 || high.Y < 0) return;
            var all = CollectionsMarshal.AsSpan(points);
            for(var y = (int)low.Y; y <= (int)high.Y; y++)
                for(var x = (int)low.X; x <= (int)high.X; x++)
                    for(var i = heads[y * columns + x] - 1; i >= 0; i = all[i].Next - 1)
                        found.Add((all[i].World, all[i].Index, all[i].Dot));
        }
    }
}

// Where a leash is clipped on a player: anywhere on their skin, as on a minion. Ctrl held over someone on your leash (a
// chain / leather / thin / retractable one): a little dot on their skin under the mouse - click, or hold and drag it
// about: the clip goes there. Ctrl + the mouse wheel then: the clip further out of the skin / in closer. Kept as a spot
// on the skin (its rest-pose place), so it stays on it as they move - and the others in sync see it there too.
internal sealed partial class LeashMouse {
    private readonly List<LeashLine> spotLines = new();
    private readonly List<(nint Actor, LeashLine? Line)> spotTargets = new();
    private LeashLine? spotDragging;

    private List<(nint Actor, LeashLine? Line)> SpotTargets() {
        spotTargets.Clear();
        foreach(var line in spotLines) spotTargets.Add((line.Actor, line));
        return spotTargets;
    }

    private static void DrawClipDot(Vector2 dot) {
        var draw = ImGui.GetForegroundDrawList();
        var r = 4.5f * UiScale;
        draw.AddCircleFilled(dot, r, 0xE0FFFFFF);
        draw.AddCircle(dot, r, 0xC0000000, 16, 1.5f);
    }

    /// <summary>Ctrl over a player on your leash: the dot on their skin under the mouse - a click / drag puts the clip
    /// there; the wheel (once it has a spot of its own) moves it out of the skin / in closer. True: the mouse is this's.</summary>
    private unsafe bool UpdateLeashSpot(bool grabOverlayUp) {
        var lines = spotLines;
        lines.Clear();
        // (GPose: the ones put between two there - not your own from outside it)
        if(Client.IsGPosing) { foreach(var (_, line) in leashes.Posed) if(Leashes.ThroatType(TypePart(line.Skin)) && ObjectAlive(line.Actor)) lines.Add(line); }
        else foreach(var line in leashes.Mine) if(Leashes.ThroatType(TypePart(line.Skin)) && !IsCompanion(line.Actor) && ObjectAlive(line.Actor)) lines.Add(line);
        var io = ImGui.GetIO();
        var ctrl = io.KeyCtrl || (GetAsyncKeyState(0x11) & 0x8000) != 0;
        // (let go, Ctrl up, or the leash gone: the clip stays where it was put)
        if(spotDragging != null && (!down || !ctrl || !lines.Contains(spotDragging))) {
            if(lines.Contains(spotDragging) && spotDragging.SpotRest is { } placed && leashPoints.LeashSpotNow(spotDragging.Actor, placed, spotDragging.SpotOut, out var clipAt, out _))
                soundPlayer.Play("clip_click", clipAt, 0.6f, 0.75f);
            spotDragging = null;
            return down;   // (the button still down: not a grab starting under it)
        }
        if(lines.Count == 0 || !ctrl || keys.Typing || Objects.LocalPlayer is null) return false;
        if(io.WantCaptureMouse && !grabOverlayUp) return false;   // (over a window - not our own see-through one, up while Ctrl's held)
        if(!CameraPosition(out var camera)) return false;
        var mouse = ImGui.GetMousePos();
        // Ctrl + the wheel anywhere over one whose clip has a spot of its own: the clip further out of the skin / in
        // closer - and how far out it is now, by the mouse (without a spot, the wheel's still the leash's length)
        foreach(var line in lines) {
            if(line.SpotRest == null || BodyUnderMouse(line.Actor, mouse) > 1.6f) continue;
            WheelHere(io.MouseWheel);
            if(io.MouseWheel != 0) {
                Leashes.WheelClip(line, io.MouseWheel);
                cameraZoom.Turned();
            }
            var label = $"{pairs.NameOf(line.Actor)}'s clip: {line.SpotOut * 100:0} cm out  (Ctrl + wheel)";
            var labelAt = mouse + new Vector2(16, -18) * UiScale;
            ImGui.GetForegroundDrawList().AddText(labelAt + new Vector2(1, 1), 0xE0000000, label);
            ImGui.GetForegroundDrawList().AddText(labelAt, 0xFFFFFFFF, label);
            if(io.MouseWheel != 0) return true;
            break;
        }
        var pick = spots.Pick(SkinSpotPicker.Part.Body, SpotTargets(), spotDragging, mouse, camera, UiScale);
        if(pick is not { Line: { } on } hit) return spotDragging != null;
        if(pressed) spotDragging = on;
        if(spotDragging == on) Leashes.PlaceClip(on, hit.Rest);   // (dragged: the clip follows the dot)
        DrawClipDot(hit.Dot);
        return pressed || spotDragging != null;
    }
}
