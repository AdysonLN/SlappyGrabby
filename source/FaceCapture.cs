using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// /slappy face capture (dev): a small window listing the game's face poses (as the phone's expressions), and a capture
// session while it's open. Pick one after another in it - each is played on your face and written down under its name
// (an expression emote you do yourself too) - the name, then the face frame by frame as it plays
// (20 a second), then its peak - and the next one after it. All in face_capture.jsonl in the plugin's folder; each one
// named in chat too. Your face is read before anything of ours goes on it; your idle face is off while it runs.
//
// Lines: {"session":...} - {"skeleton":[bone names],"parents":[...]} (once per face skeleton)
//   - {"name":"Smile","timeline":id,"key":"facial/pose/...","n":1} - {"t":seconds,"d":[per bone: move xyz, turn xyzw, size xyz]}...
//   - {"end":"Smile","frames":N,"peak":{"t":..,"bones":[{"bone","move","turn","size"} - only the ones off their rest]}}
// Each bone's values are its change from the skeleton's rest pose, against the bone it hangs on - the same kind of change
// the face styles are made of (FaceDelta).
public sealed partial class Plugin {
    private StreamWriter? faceCapture;
    private double faceCaptureAt, faceCaptureStarted;
    private nint faceCaptureSkeleton;
    private int faceCaptureCount;
    private ushort faceCaptureTimeline;
    private string faceCaptureName = string.Empty;
    private double faceCaptureEntryAt;
    private readonly List<(double T, float[] D)> faceCaptureFrames = new();
    private string[] faceCaptureBones = Array.Empty<string>();
    private const int FaceCaptureMostFrames = 600;   // (30 s of one expression)

    private string FaceCaptureFile => Path.Combine(Interface.GetPluginConfigDirectory(), "face_capture.jsonl");
    private bool FaceCapturing => faceCapture != null;

    internal Window faceCaptureWindow = null!;

    private void FaceCaptureStart() {
        if(faceCapture == null) {
            try {
                faceCapture = new StreamWriter(FaceCaptureFile, append: true, Encoding.UTF8, 1 << 16);
            } catch(Exception e) { Say($"[Slappy & Grabby] face capture: couldn't open the file - {e.Message}"); return; }
            faceCaptureSkeleton = 0;
            faceCaptureCount = 0;
            faceCaptureTimeline = 0;
            faceCaptureFrames.Clear();
            faceCaptureStarted = clock.Elapsed.TotalSeconds;
            if(!FaceCaptureWrite("{\"session\":\"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\"}")) return;
            Say("[Slappy & Grabby] face capture on: pick the faces one after another - each is written down under its name. Your idle face is off meanwhile. Close the window: stop.");
        }
    }

    private void CloseFaceCapture() {
        var writer = faceCapture;
        faceCapture = null;
        writer?.Dispose();
    }

    private void FaceCaptureStop() {
        FaceCaptureEnd();
        if(!FaceCapturing) return;
        var count = faceCaptureCount;
        try { CloseFaceCapture(); }
        catch(Exception e) { Say($"[Slappy & Grabby] face capture: writing failed - {e.Message}"); return; }
        Say($"[Slappy & Grabby] face capture off: {count} expression{(count == 1 ? "" : "s")} written to face_capture.jsonl in the plugin's folder.");
    }

    /// <summary>(The bone update, before our faces go on) your face as the game has it - an expression starting, playing,
    /// ending.</summary>
    private unsafe void FaceCaptureFrame() {
        if(faceCapture == null) return;
        if(SelfActor() is not { } me) return;
        var now = clock.Elapsed.TotalSeconds;
        var timeline = ((GameCharacter*)me.Address)->Timeline.TimelineSequencer.TimelineIds[HeldFaces.FaceSlot];
        // (one of ours still on the face - a DPS's, or the idle face fading out: not the game's own, nothing taken)
        var ours = faces.Of(me.Address) is { Show: > 0.001f };
        if(timeline != faceCaptureTimeline) {
            FaceCaptureEnd();
            if(!FaceCapturing) return;
            faceCaptureTimeline = timeline;
            if(timeline != 0) FaceCaptureBegin(timeline, now);
            if(!FaceCapturing) return;
        }
        if(faceCaptureTimeline == 0 || ours || now - faceCaptureAt < 0.05) return;
        faceCaptureAt = now;
        if(faceCaptureFrames.Count >= FaceCaptureMostFrames) return;
        var pose = FacePose(me.Address);
        if(pose == null || pose->Skeleton == null) return;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), pose->Skeleton->ReferencePose.Length);
        if(count <= 0 || count > 1024) return;
        var parents = pose->Skeleton->ParentIndices;
        if(faceCaptureSkeleton != (nint)pose->Skeleton || faceCaptureBones.Length != count) {
            // (a new face skeleton: its bones and what each hangs on - once)
            faceCaptureSkeleton = (nint)pose->Skeleton;
            faceCaptureBones = new string[count];
            for(var i = 0; i < count; i++) faceCaptureBones[i] = pose->Skeleton->Bones[i].Name.String ?? string.Empty;
            var head = new StringBuilder("{\"skeleton\":").Append(System.Text.Json.JsonSerializer.Serialize(faceCaptureBones)).Append(",\"parents\":[");
            for(var i = 0; i < count; i++) head.Append(i == 0 ? "" : ",").Append((int)parents[i]);
            head.Append("]}");
            if(!FaceCaptureWrite(head.ToString())) return;
            faceCaptureFrames.Clear();   // (frames against another skeleton: not mixed in)
        }
        var d = new float[count * 10];
        for(var i = 0; i < count; i++) {
            var o = i * 10;
            d[o + 6] = d[o + 7] = d[o + 8] = d[o + 9] = 1f;   // (no change: no turn, its own size)
            int p = parents[i];
            if(p < 0 || p >= i) continue;
            var (at, turn, size) = Relative(pose->ModelPose[p], pose->ModelPose[i]);
            var rest = pose->Skeleton->ReferencePose[i];
            var restSize = ToVector(rest.Scale);
            var move = at - ToVector(rest.Translation);
            var delta = Quaternion.Normalize(Quaternion.Inverse(TurnOf(rest)) * turn);
            if(!float.IsFinite(move.LengthSquared()) || !float.IsFinite(delta.W)) continue;
            d[o] = move.X; d[o + 1] = move.Y; d[o + 2] = move.Z;
            d[o + 3] = delta.X; d[o + 4] = delta.Y; d[o + 5] = delta.Z; d[o + 6] = delta.W;
            d[o + 7] = restSize.X != 0 ? size.X / restSize.X : 1f;
            d[o + 8] = restSize.Y != 0 ? size.Y / restSize.Y : 1f;
            d[o + 9] = restSize.Z != 0 ? size.Z / restSize.Z : 1f;
        }
        var t = now - faceCaptureEntryAt;
        faceCaptureFrames.Add((t, d));
        var line = new StringBuilder(d.Length * 9);
        line.Append(string.Create(CultureInfo.InvariantCulture, $"{{\"t\":{t:0.000},\"d\":["));
        for(var k = 0; k < d.Length; k++) line.Append(k == 0 ? "" : ",").Append(d[k].ToString("0.#####", CultureInfo.InvariantCulture));
        line.Append("]}");
        FaceCaptureWrite(line.ToString());
    }

    private void FaceCaptureBegin(ushort timeline, double now) {
        var name = heldFaces.IndexOf(timeline) is var at and >= 0 ? heldFaces.All()[at].Name : string.Empty;
        var key = Data.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().GetRowOrDefault(timeline) is { } row ? row.Key.ExtractText() : string.Empty;
        if(name.Length == 0) name = key.Length > 0 ? key : $"#{timeline}";
        faceCaptureName = name;
        faceCaptureCount++;
        faceCaptureEntryAt = now;
        faceCaptureAt = 0;
        faceCaptureFrames.Clear();
        if(!FaceCaptureWrite($"{{\"name\":{System.Text.Json.JsonSerializer.Serialize(name)},\"timeline\":{timeline},\"key\":{System.Text.Json.JsonSerializer.Serialize(key)},\"n\":{faceCaptureCount}}}")) return;
        Say($"[Slappy & Grabby] face capture #{faceCaptureCount}: {name}");
    }

    /// <summary>The expression playing is over (or another's started): its end, with its peak - the frame furthest from
    /// the face at rest.</summary>
    private void FaceCaptureEnd() {
        if(faceCaptureTimeline == 0 || faceCapture == null) return;
        var name = faceCaptureName;
        var frames = faceCaptureFrames.Count;
        var sb = new StringBuilder();
        sb.Append("{\"end\":").Append(System.Text.Json.JsonSerializer.Serialize(name)).Append(",\"frames\":").Append(frames);
        if(frames > 0) {
            var best = 0;
            var bestScore = -1f;
            for(var f = 0; f < frames; f++) {
                var score = 0f;
                var d = faceCaptureFrames[f].D;
                for(var o = 0; o + 9 < d.Length; o += 10)
                    score += new Vector3(d[o], d[o + 1], d[o + 2]).Length() * 100f + 2f * MathF.Acos(Math.Clamp(MathF.Abs(d[o + 6]), 0f, 1f));
                if(score > bestScore) { bestScore = score; best = f; }
            }
            var (t, peak) = faceCaptureFrames[best];
            string F(float v) => v.ToString("0.00000", CultureInfo.InvariantCulture);
            sb.Append(string.Create(CultureInfo.InvariantCulture, $",\"peak\":{{\"t\":{t:0.000},\"bones\":["));
            var written = 0;
            for(var i = 0; i < faceCaptureBones.Length && i * 10 + 9 < peak.Length; i++) {
                var o = i * 10;
                var bone = faceCaptureBones[i];
                if(bone.Length == 0 || bone == "j_kao") continue;
                var move = new Vector3(peak[o], peak[o + 1], peak[o + 2]);
                var size = new Vector3(peak[o + 7], peak[o + 8], peak[o + 9]);
                // (unchanged from rest: left out)
                if(move.Length() < 0.00005f && MathF.Abs(peak[o + 6]) > 0.99999f && Vector3.Distance(size, Vector3.One) < 0.001f) continue;
                sb.Append(written++ == 0 ? "" : ",")
                  .Append("{\"bone\":").Append(System.Text.Json.JsonSerializer.Serialize(bone)).Append(",\"move\":[").Append(F(move.X)).Append(',').Append(F(move.Y)).Append(',').Append(F(move.Z))
                  .Append("],\"turn\":[").Append(F(peak[o + 3])).Append(',').Append(F(peak[o + 4])).Append(',').Append(F(peak[o + 5])).Append(',').Append(F(peak[o + 6]))
                  .Append("],\"size\":[").Append(F(size.X)).Append(',').Append(F(size.Y)).Append(',').Append(F(size.Z)).Append("]}");
            }
            sb.Append("]}");
        }
        sb.Append('}');
        if(FaceCaptureWrite(sb.ToString(), flush: true) && frames == 0)
            Say($"[Slappy & Grabby] face capture: {name} - no frames (a DPS or idle face was on you)");
        faceCaptureFrames.Clear();
        faceCaptureTimeline = 0;
    }

    private bool FaceCaptureWrite(string line, bool flush = false) {
        if(faceCapture is not { } writer) return false;
        try {
            writer.WriteLine(line);
            if(flush) writer.Flush();
            return true;
        } catch(Exception e) {
            try { CloseFaceCapture(); } catch(Exception) { }
            Say($"[Slappy & Grabby] face capture: writing failed - {e.Message}");
            return false;
        }
    }

    /// <summary>(The window) a face picked: played on you - the same one again, written down again.</summary>
    private void FaceCapturePick(int index) {
        var list = heldFaces.All();
        if(index < 0 || index >= list.Count) return;
        var again = heldFaces.Mine == list[index].Id;
        heldFaces.Wear(list[index].Id);
        if(again) FaceCaptureEnd();   // (the slot keeps the same pose: begun anew next frame)
    }

    internal sealed class FaceCaptureWindow(Plugin plugin)
        : ZoomWindow("Face Capture###GrabbySlappyFaceCapture", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
        public override void OnOpen() => plugin.FaceCaptureStart();

        public override void OnClose() {
            plugin.FaceCaptureStop();
            if(!plugin.phoneUp) plugin.heldFaces.Stop();   // (the face let go: the game's own back)
        }

        protected override void DrawBody() {
            var list = plugin.heldFaces.All();
            if(list.Count == 0) { ImGui.TextColored(Look.Muted, "No face poses found."); return; }
            var at = plugin.heldFaces.IndexOf(plugin.heldFaces.Mine);
            ImGui.TextColored(Look.Soft, at >= 0 ? $"{list[at].Name}  ({at + 1}/{list.Count})" : $"{list.Count} faces - pick one");
            if(ImGui.Button("<##fcback")) plugin.FaceCapturePick(at <= 0 ? list.Count - 1 : at - 1);
            ImGui.SameLine();
            if(ImGui.Button("Again##fcagain") && at >= 0) plugin.FaceCapturePick(at);
            if(ImGui.IsItemHovered()) PluginTip.Text("The same face again - written down again.");
            ImGui.SameLine();
            if(ImGui.Button(">##fcnext")) plugin.FaceCapturePick(at < 0 ? 0 : (at + 1) % list.Count);
            ImGui.SameLine();
            ImGui.BeginDisabled(plugin.heldFaces.Mine == 0);
            if(ImGui.Button("Off##fcoff")) plugin.heldFaces.Stop();
            ImGui.EndDisabled();
            ImGui.Separator();
            if(ImGui.BeginChild("##fclist", new Vector2(ImGui.GetFontSize() * 16f, ImGui.GetFontSize() * 22f), true)) {
                for(var k = 0; k < list.Count; k++) {
                    if(ImGui.Selectable($"{k + 1}. {list[k].Name}##fc{k}", k == at)) plugin.FaceCapturePick(k);
                    if(k == at && ImGui.IsWindowAppearing()) ImGui.SetScrollHereY();
                }
            }
            ImGui.EndChild();
            ImGui.TextColored(Look.Muted, $"Logged: {plugin.faceCaptureCount}  -  face_capture.jsonl");
        }
    }
}
