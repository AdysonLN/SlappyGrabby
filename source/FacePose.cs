using System;
using System.Collections.Generic;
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
/// <param name="poses">The folder with your poses: where one goes, till you've picked another.</param>
internal sealed class FacePoseExport(Settings settings, Action save, Func<string> poses) {
    private sealed class Ask {
        public required nint Actor;
        public required string Name;
        public required double Asked;
        public volatile string? Json;
    }
    private volatile Ask? asked;
    private readonly FileDialogManager files = new();

    internal bool Busy => asked != null;
    private static nint You => SelfActor()?.Address ?? 0;

    internal void Export(string name) {
        if(You is var me && me == 0) return;
        asked = new Ask { Actor = me, Name = name, Asked = clock.Elapsed.TotalSeconds };
    }

    // ---- the frames: each bone against the one it hangs on, so one's right however the head's turned since
    private const double Every = 1.0 / 24, Settles = .7;   // (an expression just put on: once it's all there)
    private readonly object gate = new();
    private readonly List<(Vector3 At, Quaternion Turn, Vector3 Size)[]> frames = new();
    private string framesOf = string.Empty;   // (the face they're of, as it was set)
    private int most;
    private double from, lastAt;
    private int seen = -100;            // (the Face window was last open)

    /// <summary>The slider's shown, and the frame it's on held on your face.</summary>
    internal bool Open { get; private set; }
    internal int Frame { get; private set; }
    internal void Show(bool on) => Open = on;
    internal void Hold(int frame) => Frame = frame;

    /// <summary>How many there are.</summary>
    internal int Frames { get { lock(gate) return frames.Count; } }

    /// <summary>(The Face window, each frame it's open) the face as it's set now: another one's frames let go of.</summary>
    internal void Watch() {
        var c = settings;
        var set = FormattableString.Invariant($"{You:X} {c.IdleFace} {(c.IdleFaceCombine ? c.IdleFaceMouth : -1)} {c.IdleFaceStrength} {(c.IdleFaceLinked ? -1 : c.IdleMouthStrength)} {(c.IdleFaceLinked ? -1 : c.IdleCheekStrength)} {c.IdleFaceTongue} {c.IdleFaceTongueLift} {c.IdleFaceTongueSide}");
        if(renderFrame - seen > 10) Open = false;   // (shut meanwhile)
        seen = renderFrame;
        lock(gate) {
            if(set != framesOf) {
                framesOf = set;
                frames.Clear();
                from = clock.Elapsed.TotalSeconds + Settles;
                // (once round its own movement)
                var round = MathF.Max(IdleLookFor(c.IdleFace)?.Seconds ?? 0, c.IdleFaceCombine ? IdleLookFor(c.IdleFaceMouth)?.Seconds ?? 0 : 0);
                most = (int)(Math.Clamp(round, 3, 9) / Every);
                Frame = 0;
            }
        }
    }

    /// <summary>(The bone update) your face as it would be now, kept - till there's enough of it.</summary>
    internal void Keep(nint actor, FaceMood mood, (Vector3 At, Quaternion Turn, Vector3 Size)[] local, double now) {
        if(renderFrame - seen > 4 || !mood.Idle || mood.Show < .98f || now < from || now - lastAt < Every || You != actor) return;
        lock(gate) {
            if(frames.Count >= most) return;
            if(frames.Count > 0 && frames[0].Length != local.Length) frames.Clear();   // (another face's bones)
            frames.Add(((Vector3, Quaternion, Vector3)[])local.Clone());
            lastAt = now;
        }
    }

    /// <summary>(The bone update) the frame the slider's on, while it's open - null: the face moves on as ever.</summary>
    internal (Vector3 At, Quaternion Turn, Vector3 Size)[]? Held(nint actor, int count) {
        if(!Open || renderFrame - seen > 4 || You != actor) return null;
        lock(gate) {
            if(frames.Count == 0) return null;
            var frame = frames[Math.Clamp(Frame, 0, frames.Count - 1)];
            return frame.Length == count ? frame : null;
        }
    }

    /// <summary>(The bone update, the face just put on) asked for: the held frame taken down.</summary>
    internal unsafe void Take(nint actor, bool held, hkaPose* pose, hkQsTransformf[] result) {
        if(asked is not { Json: null } ask || ask.Actor != actor || !held) return;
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
    internal void Update() {
        files.Draw();
        if(asked is not { } ask) return;
        if(ask.Json is not { } json) {
            if(clock.Elapsed.TotalSeconds - ask.Asked < 2.5) return;
            asked = null;
            Say("[Slappy & Grabby] couldn't read your face - bring it into view and try again.");
            return;
        }
        asked = null;
        Open = false;
        var folder = settings.FacePoseFolder;
        if(string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) {
            folder = poses();
            try { Directory.CreateDirectory(folder); } catch(Exception) { folder = null; }
        }
        var name = new StringBuilder();
        foreach(var c in ask.Name) name.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
        files.SaveFileDialog("Save this face", "Pose{.pose}", name.Length > 0 ? name.ToString() : "Face", ".pose", (ok, path) => {
            if(!ok || string.IsNullOrWhiteSpace(path)) return;
            try {
                if(!path.EndsWith(".pose", StringComparison.OrdinalIgnoreCase)) path += ".pose";
                File.WriteAllText(path, json);
                settings.FacePoseFolder = Path.GetDirectoryName(path);
                save();
                Say($"[Slappy & Grabby] saved {Path.GetFileName(path)}.");
            } catch(Exception ex) {
                Say($"[Slappy & Grabby] couldn't save it there ({ex.GetType().Name}).");
                Log.Warning($"[face] pose export failed: {ex}");
            }
        }, folder, true);
    }
}
