using System;
using System.IO;
using System.Numerics;
using System.Text;
using Dalamud.Interface.ImGuiFileDialog;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The Face window's Export Pose: your face as it's worn, saved as a .pose file that Brio and Anamnesis load as an
// expression - the head and the face's own bones, nothing else (Brio takes a file of only those for one). Which moment of
// it is picked on a slider: a while of the expression's kept, frame by frame, as long as the window's open - and the frame
// the slider's on is held on your face.
public sealed partial class Plugin {
    internal sealed class FacePoseAsk {
        public required nint Actor;
        public required string Name;
        public required double Asked;
        public volatile string? Json;
    }
    private volatile FacePoseAsk? facePoseAsk;
    private readonly FileDialogManager facePoseFiles = new();

    internal bool FacePoseBusy => facePoseAsk != null;

    internal void ExportFacePose(string name) {
        if(SelfActor() is not { } me) return;
        facePoseAsk = new FacePoseAsk { Actor = me.Address, Name = name, Asked = clock.Elapsed.TotalSeconds };
    }

    // ---- the frames: each bone against the one it hangs on, so one's right however the head's turned since
    private const double FaceFrameEvery = 1.0 / 24, FaceFrameSettles = .7;   // (an expression just put on: once it's all there)
    private readonly object faceFramesLock = new();
    private readonly System.Collections.Generic.List<(Vector3 At, Quaternion Turn, Vector3 Size)[]> faceFrames = new();
    private string faceFramesOf = string.Empty;   // (the face they're of, as it was set)
    private int faceFramesMost;
    private double faceFramesFrom, faceFrameAt;
    private int faceFramesSeen = -100;            // (the Face window was last open)
    internal bool FacePoseOpen;
    internal int FacePoseFrame;

    /// <summary>(The Face window, each frame it's open) the face as it's set now: another one's frames let go of. How many there are.</summary>
    internal int WatchFaceFrames() {
        var c = mainConfig;
        var set = FormattableString.Invariant($"{SelfActor()?.Address ?? 0:X} {c.IdleFace} {(c.IdleFaceCombine ? c.IdleFaceMouth : -1)} {c.IdleFaceStrength} {(c.IdleFaceLinked ? -1 : c.IdleMouthStrength)} {(c.IdleFaceLinked ? -1 : c.IdleCheekStrength)} {c.IdleFaceTongue} {c.IdleFaceTongueLift} {c.IdleFaceTongueSide}");
        if(renderFrame - faceFramesSeen > 10) FacePoseOpen = false;   // (shut meanwhile)
        faceFramesSeen = renderFrame;
        lock(faceFramesLock) {
            if(set != faceFramesOf) {
                faceFramesOf = set;
                faceFrames.Clear();
                faceFramesFrom = clock.Elapsed.TotalSeconds + FaceFrameSettles;
                // (once round its own movement)
                var round = MathF.Max(IdleLookFor(c.IdleFace)?.Seconds ?? 0, c.IdleFaceCombine ? IdleLookFor(c.IdleFaceMouth)?.Seconds ?? 0 : 0);
                faceFramesMost = (int)(Math.Clamp(round, 3, 9) / FaceFrameEvery);
                FacePoseFrame = 0;
            }
            return faceFrames.Count;
        }
    }

    /// <summary>(The bone update) your face as it would be now, kept - till there's enough of it.</summary>
    private void KeepFaceFrame(nint actor, FaceMood mood, (Vector3 At, Quaternion Turn, Vector3 Size)[] local, double now) {
        if(renderFrame - faceFramesSeen > 4 || !mood.Idle || mood.Show < .98f || now < faceFramesFrom || now - faceFrameAt < FaceFrameEvery || SelfActor()?.Address != actor) return;
        lock(faceFramesLock) {
            if(faceFrames.Count >= faceFramesMost) return;
            if(faceFrames.Count > 0 && faceFrames[0].Length != local.Length) faceFrames.Clear();   // (another face's bones)
            faceFrames.Add(((Vector3, Quaternion, Vector3)[])local.Clone());
            faceFrameAt = now;
        }
    }

    /// <summary>(The bone update) the frame the slider's on, while it's open - null: the face moves on as ever.</summary>
    private (Vector3 At, Quaternion Turn, Vector3 Size)[]? HeldFaceFrame(nint actor, int count) {
        if(!FacePoseOpen || renderFrame - faceFramesSeen > 4 || SelfActor()?.Address != actor) return null;
        lock(faceFramesLock) {
            if(faceFrames.Count == 0) return null;
            var frame = faceFrames[Math.Clamp(FacePoseFrame, 0, faceFrames.Count - 1)];
            return frame.Length == count ? frame : null;
        }
    }

    /// <summary>(The bone update, the face just put on) asked for: the held frame taken down.</summary>
    private unsafe void TakeFacePose(nint actor, bool held, hkaPose* pose, hkQsTransformf[] result) {
        if(facePoseAsk is not { Json: null } ask || ask.Actor != actor || !held) return;
        var names = pose->Skeleton->Bones;
        var bones = new StringBuilder();
        for(var i = 0; i < Math.Min(names.Length, result.Length); i++) {
            var bone = names[i].Name.String;
            if(string.IsNullOrEmpty(bone) || (bone != "j_kao" && !bone.StartsWith("j_f_", StringComparison.Ordinal) && !bone.StartsWith("j_bero", StringComparison.Ordinal))) continue;
            var (at, turn, size) = (ToVector(result[i].Translation), Quaternion.Normalize(TurnOf(result[i])), ToVector(result[i].Scale));
            if(!float.IsFinite(at.LengthSquared() + turn.LengthSquared() + size.LengthSquared())) continue;
            bones.Append(bones.Length == 0 ? "" : ",").Append('"').Append(bone).Append("\":").Append(BoneJson(at, turn, size));
        }
        // (no tags: LivePose can't read them, and loads nothing of the file)
        // (no place or turn of the whole character in it: only the face is anyone's to load)
        var none = BoneJson(Vector3.Zero, Quaternion.Identity, Vector3.Zero);
        ask.Json = "{\"FileExtension\":\".pose\",\"FileVersion\":3,\"TypeName\":\"Brio Pose\",\"ModelId\":0," +
            FormattableString.Invariant($"\"RaceSexId\":\"{DrawnRace(actor, out _):0000}\",") +
            $"\"ModelDifference\":{none},\"ModelAbsoluteValues\":{BoneJson(Vector3.Zero, Quaternion.Identity, Vector3.One)}," +
            $"\"Bones\":{{{bones}}},\"MainHand\":{{}},\"OffHand\":{{}},\"Prop\":{{}},\"Ornament\":{{}}}}";
    }

    /// <summary>(UI, each frame) taken down: where to save it.</summary>
    private void UpdateFacePoseExport() {
        facePoseFiles.Draw();
        if(facePoseAsk is not { } ask) return;
        if(ask.Json is not { } json) {
            if(clock.Elapsed.TotalSeconds - ask.Asked < 2.5) return;
            facePoseAsk = null;
            Say("[Slappy & Grabby] couldn't read your face - bring it into view and try again.");
            return;
        }
        facePoseAsk = null;
        FacePoseOpen = false;
        var folder = config.FacePoseFolder;
        if(string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) {
            folder = PosesFolder;
            try { Directory.CreateDirectory(folder); } catch(Exception) { folder = null; }
        }
        var name = new StringBuilder();
        foreach(var c in ask.Name) name.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
        facePoseFiles.SaveFileDialog("Save this face", "Pose{.pose}", name.Length > 0 ? name.ToString() : "Face", ".pose", (ok, path) => {
            if(!ok || string.IsNullOrWhiteSpace(path)) return;
            try {
                if(!path.EndsWith(".pose", StringComparison.OrdinalIgnoreCase)) path += ".pose";
                File.WriteAllText(path, json);
                config.FacePoseFolder = Path.GetDirectoryName(path);
                Save();
                Say($"[Slappy & Grabby] saved {Path.GetFileName(path)}.");
            } catch(Exception ex) {
                Say($"[Slappy & Grabby] couldn't save it there ({ex.GetType().Name}).");
                Log.Warning($"[face] pose export failed: {ex}");
            }
        }, folder, true);
    }
}
