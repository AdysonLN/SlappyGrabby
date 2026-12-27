using System;
using System.Collections.Generic;
using System.Numerics;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;
using ObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;

namespace GrabbySlappy;

// Where a face's lips meet: the spot a cigarette goes in at. Off the face's own model, as it's drawn - every race's mouth is
// somewhere else against its bones, a sculpted one again.
internal sealed class PropMouths {
    /// <summary>One point of a lip, at rest: the upper one's or the lower one's.</summary>
    internal readonly record struct LipPoint(Vector3 At, bool Upper);

    /// <summary>Which lip a point's on, by the bones it follows. Null: neither, or both as much.</summary>
    internal static bool? LipOf(ReadOnlySpan<string> bones, ReadOnlySpan<float> weights) {
        float up = 0, down = 0;
        for(var i = 0; i < bones.Length && i < weights.Length; i++) {
            if(!bones[i].StartsWith("j_f_", StringComparison.Ordinal)) continue;
            if(bones[i].StartsWith("j_f_ulip", StringComparison.Ordinal) || bones[i].StartsWith("j_f_umlip", StringComparison.Ordinal)) up += weights[i];
            else if(bones[i].StartsWith("j_f_dlip", StringComparison.Ordinal) || bones[i].StartsWith("j_f_dmlip", StringComparison.Ordinal)) down += weights[i];
        }
        return MathF.Max(up, down) < .25f || MathF.Abs(up - down) < .1f ? null : up > down;
    }

    /// <summary>A face's mouth: where the lips meet (off the middle of their bones, at rest - the face's own metres, y up, z
    /// ahead), and the lower lip's own shape there: how high it is, so far ahead of that.</summary>
    /// <see cref="Side"/>: where they meet out toward its left corner, off that (the right one's mirrored).
    internal sealed record RpMouthShape(Vector3 Off, (float Ahead, float High)[] Under, Vector3? Side = null);

    /// <summary>How steeply something so thick (half of it) can hang out of a mouth with its lower lip hardly in it: radians.</summary>
    internal static float LipHang(RpMouthShape mouth, float thick) {
        var most = .24f;
        foreach(var (ahead, high) in mouth.Under) {
            if(ahead < thick * .5f) continue;
            // (the lip's pushed down a little by it, and gives a little)
            var room = -(high - thick * .40f) - thick * .62f;
            most = MathF.Min(most, MathF.Atan2(room, ahead));
        }
        return MathF.Max(most, -.30f);
    }

    /// <summary>The lower lip's profile ahead of where they meet, the middle of it.</summary>
    internal static (float Ahead, float High)[] LipUnder(List<LipPoint> lips, Vector3 seam) {
        var wide = 0f;
        foreach(var p in lips) wide = MathF.Max(wide, MathF.Abs(p.At.X));
        var under = new List<(float, float)>();
        foreach(var p in lips) if(!p.Upper && MathF.Abs(p.At.X) < wide * .28f && p.At.Z > seam.Z && p.At.Y > seam.Y - wide * .5f) under.Add((p.At.Z - seam.Z, p.At.Y - seam.Y));
        return under.ToArray();
    }

    /// <summary>The middle of the line the lips meet along, as far to the front as they touch. (y up, z ahead)</summary>
    internal static Vector3? LipSeam(List<LipPoint> lips) {
        if(lips.Count < 8) return null;
        float low = float.MaxValue, high = float.MinValue, wide = 0;
        foreach(var p in lips) { low = MathF.Min(low, p.At.Y); high = MathF.Max(high, p.At.Y); wide = MathF.Max(wide, MathF.Abs(p.At.X)); }
        var tall = high - low;                               // (both lips, top to bottom: what the rest is measured by)
        if(!(tall > 1e-4f) || !(wide > 1e-4f)) return null;
        Vector3? best = null;
        var most = float.MinValue;
        // (the middle of the mouth; a coarse mesh has no points there: further out then)
        for(var part = .16f; part <= .5f && best == null; part += .12f) {
            foreach(var u in lips) {
                if(!u.Upper || MathF.Abs(u.At.X) > wide * part) continue;
                foreach(var d in lips) {
                    if(d.Upper || MathF.Abs(d.At.X) > wide * part) continue;
                    var gap = new Vector2(u.At.Y - d.At.Y, u.At.Z - d.At.Z).Length();
                    if(gap > tall * .16f) continue;
                    var score = (u.At.Z + d.At.Z) / 2 - gap * 1.5f;
                    if(score > most) (most, best) = (score, new Vector3(0, (u.At.Y + d.At.Y) / 2, (u.At.Z + d.At.Z) / 2));
                }
            }
        }
        return best;
    }

    private const float LipSideAt = .62f;                  // (how far out to the corner something sits there)

    /// <summary>...and out toward a corner of the mouth. Null: not to be found there.</summary>
    internal static Vector3? LipSide(List<LipPoint> lips, Vector3 seam) {
        float low = float.MaxValue, high = float.MinValue, wide = 0;
        foreach(var p in lips) { low = MathF.Min(low, p.At.Y); high = MathF.Max(high, p.At.Y); wide = MathF.Max(wide, MathF.Abs(p.At.X)); }
        Vector3? best = null;
        var most = float.MinValue;
        for(var part = .10f; part <= .3f && best == null; part += .1f)
            foreach(var u in lips) {
                if(!u.Upper || MathF.Abs(MathF.Abs(u.At.X) - wide * LipSideAt) > wide * part) continue;
                foreach(var d in lips) {
                    if(d.Upper || u.At.X * d.At.X <= 0 || MathF.Abs(MathF.Abs(d.At.X) - wide * LipSideAt) > wide * part) continue;
                    var gap = new Vector2(u.At.Y - d.At.Y, u.At.Z - d.At.Z).Length();
                    if(gap > (high - low) * .16f) continue;
                    var score = (u.At.Z + d.At.Z) / 2 - gap * 1.5f;
                    if(score > most) (most, best) = (score, new Vector3(wide * LipSideAt, (u.At.Y + d.At.Y) / 2 - seam.Y, (u.At.Z + d.At.Z) / 2 - seam.Z));
                }
            }
        return best is { } at && MathF.Abs(at.Y) < wide * .5f && at.Z < wide * .3f && at.Z > -wide ? best : null;
    }

    // ---- whose it is

    /// <summary>Someone's mouth, once their face has been read.</summary>
    internal sealed class RpMouthRead {
        public string Key = string.Empty;
        public RpMouthShape? Shape;
        public long Looked;
        public float HangFor = -1, Hang = .24f;
    }

    private readonly Dictionary<nint, RpMouthRead> read = ByAddress.Map<RpMouthRead>();
    private readonly Dictionary<nint, Vector3> seams = ByAddress.Map<Vector3>();   // (where the lips meet now: the world's)
    private readonly Dictionary<nint, (SlappyProps.Pose Lips, float Scale)> drawnLips = ByAddress.Map<(SlappyProps.Pose Lips, float Scale)>();
    private readonly Dictionary<nint, (Vector3 Lips, Vector3 Seam, float Hang, int Frame, Vector3 LipsBy, Vector3 SeamBy)> offs = ByAddress.Map<(Vector3 Lips, Vector3 Seam, float Hang, int Frame, Vector3 LipsBy, Vector3 SeamBy)>();   // (the drawn mouth, off the bones' - the face's frame)
    private readonly Dictionary<nint, int> headKnown = ByAddress.Map<int>();   // (frames in a row the drawn head's been measured)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, RpMouthShape?> shapes = new();
    private readonly HashSet<string> coming = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> tries = new();

    /// <summary>Someone's lips (the world's), and how big they are, as last measured. Null: they haven't been.</summary>
    internal (SlappyProps.Pose Lips, float Scale)? LipsOf(nint who) => drawnLips.TryGetValue(who, out var its) ? its : null;

    /// <summary>Whose lips have been measured.</summary>
    internal Dictionary<nint, (SlappyProps.Pose Lips, float Scale)>.KeyCollection Known => drawnLips.Keys;

    /// <summary>The mouth of someone whose face has been read. Null: it hasn't been, or there are no lips on it.</summary>
    internal RpMouthShape? ShapeOf(nint who) => read.TryGetValue(who, out var its) ? its.Shape : null;

    /// <summary>One of them isn't there any more, or is somebody else.</summary>
    internal void Forget(nint who) {
        read.Remove(who);
        seams.Remove(who);
        drawnLips.Remove(who);
        offs.Remove(who);
        headKnown.Remove(who);
    }

    internal void Clear() {
        read.Clear();
        seams.Clear();
        drawnLips.Clear();
        offs.Clear();
        headKnown.Clear();
    }

    /// <summary>What something for the lips goes by: where they meet - a glass by the lips as they are.</summary>
    internal SlappyProps.Pose LipsFor(nint who, SlappyProps.Prop p, SlappyProps.Pose lips) => p.Rig.Kind is "smoke" or "vape" or "sweet" or "hose" or "bong" && seams.TryGetValue(who, out var seam) ? lips with { At = seam } : lips;

    /// <summary>How steeply what they smoke hangs out of a mouth that's been read.</summary>
    /// <param name="smokes">How thick it is. Null: nothing, as it was then.</param>
    internal float HangOf(nint who, float? smokes, float scale) {
        if(!read.TryGetValue(who, out var mouth) || mouth.Shape is not { } shape) return .24f;
        if(smokes is { } its) {
            var thick = its / MathF.Max(scale, .05f);
            if(mouth.HangFor != thick) (mouth.HangFor, mouth.Hang) = (thick, LipHang(shape, thick));
        }
        return mouth.Hang;
    }

    /// <summary>How somebody's drawn: from their body's own space to the world's.</summary>
    internal readonly record struct Drawn(Vector3 At, Quaternion Turn, Vector3 Scale) {
        public Vector3 World(Vector3 model) => At + Vector3.Transform(model * Scale, Turn);
    }

    /// <summary>(Each frame) someone's mouth as the bones have it, and what's done to the head after us: where it's drawn. Kept, and given back.</summary>
    /// <param name="lips">The body's own space, as where they meet (<paramref name="seam"/>, null: not known).</param>
    /// <param name="shift">What's done to the head after us; <paramref name="measured"/>: seen on the head itself, not guessed.</param>
    internal (SlappyProps.Pose Lips, Vector3? Seam, float Hang) Measured(nint who, Vector3 lips, Vector3? seam, float hang, Quaternion face, Matrix4x4 shift, bool measured, Drawn drawn, float lastDt) {
        // (known for a while: right with it, a knock too - only what's just been found out is gone over to)
        var knownFor = headKnown[who] = !measured ? 0 : Math.Min(headKnown.GetValueOrDefault(who) + 1, 1000);
        // (and whatever comes to be known late - that, a face read - gone over to)
        var toFace = Quaternion.Inverse(face);
        var known = offs.TryGetValue(who, out var off) && renderFrame - off.Frame <= 5;
        // (off and on again without a jolt: a weight on a spring, stopped as it gets there)
        var dt = Math.Clamp(lastDt, 0, .1f);
        void Over(ref Vector3 at, ref Vector3 by, Vector3 to) {
            const float stiff = 7.5f;
            if(!known) { (at, by) = (to, Vector3.Zero); return; }
            var gap = at - to;
            // (there: with it from then on, not after it)
            if(measured && gap.Length() < (knownFor > 40 ? .04f : .004f)) { (at, by) = (to + gap * MathF.Exp(-dt * (knownFor > 40 ? 60 : 20)), Vector3.Zero); return; }
            var push = (by + gap * stiff) * dt;
            var left = MathF.Exp(-stiff * dt);
            (at, by) = (to + (gap + push) * left, (by - push * stiff) * left);
        }
        Over(ref off.Lips, ref off.LipsBy, Vector3.Transform(Vector3.Transform(lips, shift) - lips, toFace));
        Over(ref off.Seam, ref off.SeamBy, Vector3.Transform(Vector3.Transform(seam ?? lips, shift) - lips, toFace));
        off.Hang = !known ? hang : off.Hang + (hang - off.Hang) * (1 - MathF.Exp(-dt * 6));
        off.Frame = renderFrame;
        offs[who] = off;
        if(seam != null) seams[who] = drawn.World(lips + Vector3.Transform(off.Seam, face)); else seams.Remove(who);
        drawnLips[who] = (new SlappyProps.Pose(drawn.World(lips + Vector3.Transform(off.Lips, face)), Quaternion.Normalize(drawn.Turn * face)), drawn.Scale.Y);
        return (drawnLips[who].Lips, seam != null ? seams[who] : null, off.Hang);
    }

    /// <summary>(The UI side, for whoever smokes: every other second) their face as it's drawn, read once in the background.</summary>
    internal unsafe void Wanted(nint who) {
        var now = Environment.TickCount64;
        if(!read.TryGetValue(who, out var mine)) {
            ByAddress.MakeRoom(read, 64, who);
            read[who] = mine = new RpMouthRead { Looked = now - 5000 };
        }
        if(now - mine.Looked < (mine.Shape == null ? 400 : 2000)) return;
        mine.Looked = now;
        try {
            if(FaceFiles(who) is not { Count: > 0 } files) return;
            var (file, mask) = files[0];
            var key = $"{file}#{mask.Attributes:x}#{mask.Shapes:x}#{DrawnRace(who, out _)}";
            if(key == mine.Key && mine.Shape != null) return;
            if(shapes.TryGetValue(key, out var known)) { (mine.Key, mine.Shape, mine.HangFor) = (key, known, -1); return; }
            var reader = ModelReader;
            lock(coming) if(!coming.Add(key)) return;
            // (the middle of the lips' bones, at rest: what they're followed by)
            var rest = new Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)>();
            var pose = Pose(who, out _);
            if(pose == null) { lock(coming) coming.Remove(key); return; }
            var body = HandBody(who);
            foreach(var name in new[] { "j_kao", "j_kubi", "j_sebo_c" }) if(BoneIndex(body, pose, name) is >= 0 and var index) rest[name] = RestTransform(pose, index);
            AddOtherSkeletons(who, rest, new Dictionary<string, string>());
            var middle = Vector3.Zero;
            var found = 0;
            foreach(var name in KissLipJoints) if(rest.TryGetValue(name, out var joint)) { middle += joint.At; found++; }
            // (its bones aren't there yet: a face just put on. Looked at again in a moment - never "no lips" for good)
            if(found < 2) { lock(coming) coming.Remove(key); mine.Looked = now - 1600; return; }
            var unit = KissUnit(body, pose, pose->Skeleton->ReferencePose.Length);
            Background.Run("mouth read", _ => {
                RpMouthShape? shape = null;
                // (no lips in that one: in one of those next to it)
                try { if(found > 0) foreach(var (one, shown) in files) if((shape = ShapeIn(reader, one, shown, middle / found, unit)) != null) break; }
                catch(Exception ex) { Log.Warning($"[props] couldn't read the mouth of {System.IO.Path.GetFileName(file)}: {ex}"); }
                if(LoggingOn) Log.Trace("props", $"a mouth read ({System.IO.Path.GetFileName(file)}, {found} lip bones): {(shape == null ? "no lips found" : $"the lips meet {shape.Off.Y * 1000:0.0} mm up, {shape.Off.Z * 1000:0.0} ahead of their bones")}");
                // (none found: that it is only the third time)
                if(shape != null || tries.AddOrUpdate(key, 1, (_, n) => n + 1) >= 3) shapes[key] = shape;
                lock(coming) coming.Remove(key);
            });
        } catch(Exception ex) { Log.Warning($"[props] a mouth not read: {ex}"); }
    }

    private static RpMouthShape? ShapeIn(Ape.BodyReader reader, string file, (uint Attributes, uint Shapes) mask, Vector3 middle, float unit) {
        if(OpenModel(reader, file) is not { } model) return null;
        var lips = new List<LipPoint>();
        Span<float> weights = stackalloc float[8];
        var bones = new string[8];
        foreach(var mesh in model.Meshes.Span) {
            if(mesh.Slots == 0) continue;
            var palette = SkinMesh.BoneNames(model, mesh);
            if(!Array.Exists(palette, IsDroolBone)) continue;
            var shown = mesh.View(new Ape.ModelMask(mask.Attributes, mask.Shapes));
            if(shown.Hidden) continue;
            foreach(var index in shown.OriginalVertices.Span) {
                var vertex = new SkinMesh.FileVertex(mesh, index);
                var slots = vertex.Indices;
                var by = vertex.Weights;
                var n = 0;
                for(var k = 0; k < slots.Length; k++) if(by[k] > 0 && slots[k] < palette.Length) { bones[n] = palette[slots[k]]; weights[n++] = by[k]; }
                if(LipOf(bones.AsSpan(0, n), weights[..n]) is { } upper) lips.Add(new LipPoint(vertex.Position, upper));
            }
        }
        // (nowhere near the bones: a model made for something else)
        return LipSeam(lips) is { } seam && Vector3.Distance(seam, middle) < .03f * unit ? new RpMouthShape(seam - middle, LipUnder(lips, seam), LipSide(lips, seam)) : null;
    }

    /// <summary>The face's model as it's drawn, and what of it's shown - by its name, or its place among a character's (a synced
    /// one's named anything); after it those next to it.</summary>
    private static unsafe List<(string File, (uint Attributes, uint Shapes) Mask)>? FaceFiles(nint who) {
        var draw = ((GameCharacter*)who)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return null;
        var files = new List<(string File, (uint, uint) Mask)>();
        foreach(var slot in new[] { 11, 10, 12, 13 }) {
            if(slot >= characterBase->SlotCount) continue;
            var model = characterBase->Models[slot];
            if(model == null || model->ModelResourceHandle == null) continue;
            var name = ResourcePath(ref model->ModelResourceHandle->ResourceHandle.FileName);
            var bar = name.LastIndexOf('|');
            if(bar >= 0) name = name[(bar + 1)..];
            if(!name.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) continue;
            var one = (name, (model->EnabledAttributeIndexMask, model->EnabledShapeKeyIndexMask));
            if(name.EndsWith("_fac.mdl", StringComparison.OrdinalIgnoreCase)) files.Insert(0, one); else files.Add(one);
        }
        return files;
    }
}
