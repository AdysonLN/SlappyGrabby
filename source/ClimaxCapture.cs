using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace GrabbySlappy;

// The capture (dev): while the timeline's test sequence (or /slappy climax test) runs, every frame - after everything of
// ours has posed the bodies - where the bones that matter are, as they'll be drawn: hips, back, neck, the head in each
// skeleton that has one (the body's, the face's, the hair's), the ears, the arms and hands, the legs, feet and toes -
// yours and your partner's - with what the sequence and the climax were doing, and where the hands and feet were meant
// to stay. Written to climax_capture.jsonl in the plugin's folder, one line a frame - to read what went wrong.
internal sealed class ClimaxCapture(Scene scene, TestCopy copyForTests, Faces faces, Func<IGameObject?> selfActor) {
    private static readonly string[] CaptureBones = {
        "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao", "j_mimi_l", "j_mimi_r",
        "j_ude_a_l", "j_ude_b_l", "j_te_l", "j_ude_a_r", "j_ude_b_r", "j_te_r", "j_hito_a_l", "j_hito_a_r",
        "j_asi_a_l", "j_asi_b_l", "j_asi_d_l", "j_asi_e_l", "j_asi_a_r", "j_asi_b_r", "j_asi_d_r", "j_asi_e_r",
    };
    private StreamWriter? captureWriter;
    private double captureStarted, captureUntil;
    private int captureLines;
    private readonly List<(string End, Vector3 At)> captureTargets = new();   // (where the hands and feet were held to, this frame)

    internal void ClearCaptureTargets() => captureTargets.Clear();
    internal void CaptureThis(string end, Vector3 at) => captureTargets.Add((end, at));

    private bool CaptureOn => captureWriter != null;
    private string CaptureFile => Path.Combine(Interface.GetPluginConfigDirectory(), "climax_capture.jsonl");

    private readonly HashSet<nint> captureFaceNamed = ByAddress.Set();

    /// <summary>/slappy capture (dev): the same, any time - a minute of it (a DPS's faces, say); again: stopped.</summary>
    internal void CaptureCommand() {
        if(CaptureOn) { CaptureStop(); return; }
        CaptureStart(60);
        Say(CaptureOn ? "[Slappy & Grabby] capture started (up to a minute) - /slappy capture again to stop it."
                      : "[Slappy & Grabby] capture: couldn't open the file.");
    }

    internal void CaptureStart(double seconds) {
        CaptureStop();
        captureFaceNamed.Clear();
        try {
            captureWriter = new StreamWriter(CaptureFile, false, Encoding.UTF8, 1 << 16);
            captureStarted = clock.Elapsed.TotalSeconds;
            captureUntil = captureStarted + seconds;
            captureLines = 0;
        } catch(Exception ex) { captureWriter = null; Log.Warning($"[capture] couldn't start ({ex})"); }
    }

    internal void CaptureStop() => CloseCapture(null);

    private void CloseCapture(Exception? failure) {
        if(captureWriter is not { } writer) return;
        captureWriter = null;
        // Dispose flushes too, and closes the file even when that fails.
        try { writer.Dispose(); } catch(Exception ex) { failure ??= ex; }
        if(failure != null) Log.Warning(failure, "[capture] writing failed");
        else if(LoggingOn) Log.Debug($"[climax] capture saved: {captureLines} frames (climax_capture.jsonl)");
    }

    /// <summary>(The bone update, last of all) this frame written down.</summary>
    internal void Frame(Sequence.State? sequence, Climaxes.Timing mine) {
        if(captureWriter is not { } w) return;
        var now = clock.Elapsed.TotalSeconds;
        if(now > captureUntil) { CaptureStop(); return; }
        if(selfActor() is not { } self) return;
        var sb = new StringBuilder(4096);
        var inv = CultureInfo.InvariantCulture;
        sb.Append(string.Create(inv, $"{{\"t\":{now - captureStarted:0.0000},\"frame\":{renderFrame}"));
        if(sequence is { } playing) sb.Append(string.Create(inv, $",\"seq\":\"{playing.PartName}\",\"seqT\":{now - playing.StartedAt:0.000},\"held\":{playing.HeldFrame:0.00}"));
        var rt = mine.ReceiverT(now);
        if(rt >= 0) sb.Append(string.Create(inv, $",\"climaxT\":{rt:0.000},\"wave\":{(rt > ReceiverBuild ? ReceiverWave(rt - ReceiverBuild) : 0f):0.000}"));
        if(captureTargets.Count > 0) {
            sb.Append(",\"targets\":{");
            for(var i = 0; i < captureTargets.Count; i++) {
                var (end, at) = captureTargets[i];
                sb.Append(i == 0 ? "" : ",").Append(string.Create(inv, $"\"{end}\":[{at.X:0.#####},{at.Y:0.#####},{at.Z:0.#####}]"));
            }
            sb.Append('}');
        }
        var who = new List<(string Name, nint Actor)> { ("me", self.Address) };
        var partner = TimelinePartner(self.Address, scene, copyForTests.Address);
        if(partner != 0) who.Add(("pair", partner));
        foreach(var (name, actor) in who) {
            sb.Append(",\"").Append(name).Append("\":{");
            CaptureActor(sb, actor);
            sb.Append('}');
        }
        sb.Append('}');
        try { w.WriteLine(sb.ToString()); captureLines++; } catch(Exception ex) { CloseCapture(ex); }
    }

    /// <summary>One body's bones: in every skeleton it has (p0 the body, then the face's, hair's...) - in its model space.</summary>
    private unsafe void CaptureActor(StringBuilder sb, nint actor) {
        var inv = CultureInfo.InvariantCulture;
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount > 64) return;
        // A custom skeleton may have none of the body bones below.
        var start = sb.Length;
        string Comma() => sb.Length == start ? "" : ",";
        if(TimelineBase(actor, out var time, out _) != null) sb.Append(string.Create(inv, $"\"anim\":{time * TimelineFps:0.00}"));
        // (the face as we drive it: how far gone, as shown, how much it's ours, the reaction now and the one fading)
        if(faces.Of(actor) is { } mood)
            sb.Append(Comma()).Append(string.Create(inv, $"\"mood\":[{mood.Arousal:0.###},{mood.ArousalShown:0.###},{mood.Show:0.###},{(mood.Flash != null ? mood.FlashEnvelope(clock.Elapsed.TotalSeconds) * mood.FlashPeak : 0f):0.###},{(mood.Prev != null ? mood.PrevWeight * mood.PrevFade(clock.Elapsed.TotalSeconds) : 0f):0.###},{(mood.Giver ? 1 : 0)}]"));
        // (every face bone where it is - from the skeleton with the face in it)
        for(var p = 1; p < skeleton->PartialSkeletonCount; p++) {
            var facePose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(facePose == null || facePose->Skeleton == null) continue;
            var fb = facePose->Skeleton->Bones;
            var fc = Math.Min(fb.Length, facePose->ModelPose.Length);
            var isFace = false;
            for(var i = 0; i < fc && !isFace; i++) if((fb[i].Name.String ?? string.Empty).StartsWith("j_f_", StringComparison.Ordinal)) isFace = true;
            if(!isFace) continue;
            sb.Append(Comma()).Append("\"face\":[");
            for(var i = 0; i < fc; i++) {
                var t = facePose->ModelPose[i];
                sb.Append(i == 0 ? "" : ",").Append(string.Create(inv, $"{t.Translation.X:0.#####},{t.Translation.Y:0.#####},{t.Translation.Z:0.#####}"));
            }
            sb.Append(']');
            if(captureFaceNamed.Add(actor)) {
                sb.Append(",\"faceNames\":[");
                for(var i = 0; i < fc; i++) sb.Append(i == 0 ? "" : ",").Append(System.Text.Json.JsonSerializer.Serialize(fb[i].Name.String ?? ""));
                sb.Append(']');
            }
            break;
        }
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length > 4096) continue;
            var bones = pose->Skeleton->Bones;
            var count = Math.Min(bones.Length, pose->ModelPose.Length);
            for(var i = 0; i < count; i++) {
                var name = bones[i].Name.String ?? string.Empty;
                if(Array.IndexOf(CaptureBones, name) < 0) continue;
                var t = pose->ModelPose[i];
                var q = new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
                sb.Append(Comma()).Append(string.Create(inv,
                    $"\"{name}@{p}\":[{t.Translation.X:0.#####},{t.Translation.Y:0.#####},{t.Translation.Z:0.#####},{q.X:0.####},{q.Y:0.####},{q.Z:0.####},{q.W:0.####}]"));
            }
        }
    }
}
