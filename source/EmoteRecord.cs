using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// /slappy emote record (dev): how far each of your bones turns in the game's own animations - emotes, dances, combat,
// sitting - noted while it's on, kept on the furthest each ever went; again: saved (emote_limits.json in the plugin's
// folder, added to what's there from before). What joint limits can be set from: each bone's turn off its rest pose,
// against its parent, as a turn about X, Y and Z in its own rest axes (degrees) and the most it turned in all.
// Only the game's animation is noted: a frame anything of ours poses you is skipped, and so is a bone still as we left it.
internal sealed class EmoteRecorder(Scene scene, Crouching crouching, Func<IGameObject?> selfActor, Func<nint, bool> handsOrKiss, Func<bool> dangling) {
    private sealed class EmoteRange {
        public float[] Min = { float.MaxValue, float.MaxValue, float.MaxValue };
        public float[] Max = { float.MinValue, float.MinValue, float.MinValue };
        public float Most;
        public long Samples;
        // (the same turn split in two: its twist round the bone's own length (X), and the bend that's left (Y, Z) - the
        // bend's what makes a joint look broken, whichever bone the twist's carried by)
        public float TwistMin = float.MaxValue, TwistMax = float.MinValue;
        public float[] BendMin = { float.MaxValue, float.MaxValue }, BendMax = { float.MinValue, float.MinValue };
        public float BendMost;
        public long SplitSamples;
    }

    private bool emoteRecording;
    private Dictionary<string, EmoteRange> emoteRanges = new();
    private long emoteFrames, emoteSkipped;
    private double emoteSavedAt;
    private nint emoteNamesOf;
    private string[] emoteNames = Array.Empty<string>();

    private string EmoteRecordFile => Path.Combine(Interface.GetPluginConfigDirectory(), "emote_limits.json");

    internal void EmoteRecordCommand() {
        if(!emoteRecording) {
            emoteRanges = LoadEmoteRanges();
            emoteFrames = emoteSkipped = 0;
            emoteRecording = true;
            emoteSavedAt = clock.Elapsed.TotalSeconds;
            Say($"[Slappy & Grabby] emote record on: play emotes, dances, combat, sitting... every bone's furthest turn is noted ({emoteRanges.Count} bones known from before). /slappy emote record again: stop and save.");
            return;
        }
        emoteRecording = false;
        var saved = SaveEmoteRanges();
        Say(saved ? $"[Slappy & Grabby] emote record off: {emoteRanges.Count} bones, {emoteFrames} frames noted ({emoteSkipped} skipped while posed) - saved to emote_limits.json in the plugin's folder."
                  : "[Slappy & Grabby] emote record off - saving failed (see /xllog).");
    }

    /// <summary>The bone update, first thing (before anything of ours poses you): your bones as the game animated them.</summary>
    internal unsafe void EmoteRecordFrame() {
        if(!emoteRecording || selfActor() is not { } me) return;
        var actor = me.Address;
        // (anything of ours posing you now: not the game's animation - skipped)
        if(handsOrKiss(actor) || scene.Stances.Has(actor) ||
           scene.Carries.Has(actor) || scene.Dps.Has(actor) ||
           dangling() || crouching.Level(actor) > 0.001f) { emoteSkipped++; return; }
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), pose->Skeleton->ReferencePose.Length);
        if(count <= 0 || count > 4096) return;
        var body = HandBody(actor);
        var other = BodyFor(actor);
        var parents = pose->Skeleton->ParentIndices;
        // (the bones' names: read once a skeleton)
        if(emoteNamesOf != (nint)pose->Skeleton || emoteNames.Length != count) {
            emoteNamesOf = (nint)pose->Skeleton;
            emoteNames = new string[count];
            for(var i = 0; i < count; i++) emoteNames[i] = pose->Skeleton->Bones[i].Name.String ?? string.Empty;
        }
        var names = emoteNames;
        for(var i = 0; i < count; i++) {
            int parent = parents[i];
            if(parent < 0 || parent >= count) continue;
            if(!PeekModel(pose, i, out var bone) || !PeekModel(pose, parent, out var up)) continue;
            // (still as we left it - not posed again by the game: not its animation)
            if((body.Last.TryGetValue(i, out var w1) && w1.Valid && Same(bone, w1.Result)) || (other.Last.TryGetValue(i, out var w2) && w2.Valid && Same(bone, w2.Result))) continue;
            var turn = Quaternion.Normalize(new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W));
            var upTurn = Quaternion.Normalize(new Quaternion(up.Rotation.X, up.Rotation.Y, up.Rotation.Z, up.Rotation.W));
            var local = Quaternion.Normalize(Quaternion.Inverse(upTurn) * turn);
            var r = pose->Skeleton->ReferencePose[i].Rotation;
            var rest = Quaternion.Normalize(new Quaternion(r.X, r.Y, r.Z, r.W));
            var off = Quaternion.Normalize(Quaternion.Inverse(rest) * local);
            if(off.W < 0) off = Quaternion.Negate(off);
            var angle = 2f * MathF.Acos(Math.Clamp(off.W, -1f, 1f));
            var s = MathF.Sqrt(MathF.Max(1f - off.W * off.W, 0f));
            var vec = s > 1e-6f ? new Vector3(off.X, off.Y, off.Z) / s * angle : Vector3.Zero;
            vec *= 180f / MathF.PI;
            if(!float.IsFinite(vec.X + vec.Y + vec.Z)) continue;
            var name = names[i];
            if(name.Length == 0) continue;
            if(!emoteRanges.TryGetValue(name, out var range)) emoteRanges[name] = range = new EmoteRange();
            for(var k = 0; k < 3; k++) {
                var v = k == 0 ? vec.X : k == 1 ? vec.Y : vec.Z;
                if(v < range.Min[k]) range.Min[k] = v;
                if(v > range.Max[k]) range.Max[k] = v;
            }
            range.Most = MathF.Max(range.Most, angle * 180f / MathF.PI);
            range.Samples++;
            // (split: the twist round X, the bend left over)
            var twistQ = new Quaternion(off.X, 0f, 0f, off.W);
            if(twistQ.LengthSquared() > 1e-10f) {
                twistQ = Quaternion.Normalize(twistQ);
                var twist = 2f * MathF.Atan2(twistQ.X, twistQ.W) * 180f / MathF.PI;
                if(twist > 180f) twist -= 360f;
                if(twist < -180f) twist += 360f;
                var bendQ = Quaternion.Normalize(off * Quaternion.Inverse(twistQ));
                if(bendQ.W < 0) bendQ = Quaternion.Negate(bendQ);
                var bendAngle = 2f * MathF.Acos(Math.Clamp(bendQ.W, -1f, 1f));
                var bs = MathF.Sqrt(MathF.Max(1f - bendQ.W * bendQ.W, 0f));
                var bendVec = (bs > 1e-6f ? new Vector3(bendQ.X, bendQ.Y, bendQ.Z) / bs * bendAngle : Vector3.Zero) * (180f / MathF.PI);
                if(float.IsFinite(twist + bendVec.Y + bendVec.Z)) {
                    range.TwistMin = MathF.Min(range.TwistMin, twist);
                    range.TwistMax = MathF.Max(range.TwistMax, twist);
                    range.BendMin[0] = MathF.Min(range.BendMin[0], bendVec.Y); range.BendMax[0] = MathF.Max(range.BendMax[0], bendVec.Y);
                    range.BendMin[1] = MathF.Min(range.BendMin[1], bendVec.Z); range.BendMax[1] = MathF.Max(range.BendMax[1], bendVec.Z);
                    range.BendMost = MathF.Max(range.BendMost, bendAngle * 180f / MathF.PI);
                    range.SplitSamples++;
                }
            }
        }
        emoteFrames++;
        // (saved now and then as well - a crash doesn't lose it all)
        var now = clock.Elapsed.TotalSeconds;
        if(now - emoteSavedAt > 30) { emoteSavedAt = now; SaveEmoteRanges(); }
    }

    private Dictionary<string, EmoteRange> LoadEmoteRanges() {
        var ranges = new Dictionary<string, EmoteRange>();
        try {
            if(!File.Exists(EmoteRecordFile)) return ranges;
            using var doc = JsonDocument.Parse(File.ReadAllText(EmoteRecordFile));
            if(!doc.RootElement.TryGetProperty("bones", out var bones) || bones.ValueKind != JsonValueKind.Object) return ranges;
            foreach(var b in bones.EnumerateObject()) {
                var e = new EmoteRange();
                var x = b.Value;
                if(x.TryGetProperty("min", out var min) && min.GetArrayLength() == 3 && x.TryGetProperty("max", out var max) && max.GetArrayLength() == 3)
                    for(var k = 0; k < 3; k++) { e.Min[k] = min[k].GetSingle(); e.Max[k] = max[k].GetSingle(); }
                if(x.TryGetProperty("most", out var most)) e.Most = most.GetSingle();
                if(x.TryGetProperty("samples", out var samples)) e.Samples = samples.GetInt64();
                if(x.TryGetProperty("twist", out var tw) && tw.GetArrayLength() == 2) { e.TwistMin = tw[0].GetSingle(); e.TwistMax = tw[1].GetSingle(); }
                if(x.TryGetProperty("bend_min", out var bmin) && bmin.GetArrayLength() == 2 && x.TryGetProperty("bend_max", out var bmax) && bmax.GetArrayLength() == 2)
                    for(var k = 0; k < 2; k++) { e.BendMin[k] = bmin[k].GetSingle(); e.BendMax[k] = bmax[k].GetSingle(); }
                if(x.TryGetProperty("bend_most", out var bm)) e.BendMost = bm.GetSingle();
                if(x.TryGetProperty("split_samples", out var ss)) e.SplitSamples = ss.GetInt64();
                ranges[b.Name] = e;
            }
        } catch(Exception ex) { Log.Warning($"[emote record] couldn't read the saved ranges ({ex}) - starting fresh"); }
        return ranges;
    }

    private bool SaveEmoteRanges() {
        try {
            var bones = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach(var (name, r) in emoteRanges) {
                if(r.Samples == 0) continue;
                bones[name] = r.SplitSamples > 0
                    ? new { min = r.Min.Select(v => MathF.Round(v, 1)).ToArray(), max = r.Max.Select(v => MathF.Round(v, 1)).ToArray(), most = MathF.Round(r.Most, 1), samples = r.Samples,
                            twist = new[] { MathF.Round(r.TwistMin, 1), MathF.Round(r.TwistMax, 1) }, bend_min = r.BendMin.Select(v => MathF.Round(v, 1)).ToArray(),
                            bend_max = r.BendMax.Select(v => MathF.Round(v, 1)).ToArray(), bend_most = MathF.Round(r.BendMost, 1), split_samples = r.SplitSamples }
                    : (object)new { min = r.Min.Select(v => MathF.Round(v, 1)).ToArray(), max = r.Max.Select(v => MathF.Round(v, 1)).ToArray(), most = MathF.Round(r.Most, 1), samples = r.Samples };
            }
            var json = JsonSerializer.Serialize(new { note = "degrees off each bone's rest turn against its parent, about its own rest X / Y / Z (min, max) and in all (most); split: the twist round X (min, max) and the bend left over about Y / Z (bend_min, bend_max, bend_most)", bones }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(EmoteRecordFile, json);
            return true;
        } catch(Exception ex) { Log.Warning($"[emote record] saving failed ({ex})"); return false; }
    }
}
