using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// /slappy pose record <label> (dev): 60 frames of every bone of you and of whoever's posed with you - before the hands are
// posed, and as drawn, Customize+ and all - written to poses\<label>_<time>.pose in the plugin's folder. "Looks the same"
// measured: the same scene recorded with two builds and compared (tests/PoseCompare). It only reads. Off: two null tests a frame.
public sealed partial class Plugin {
    private void PoseRecordCommand(string label) {
        if(PoseRecorder.Now != null) { Chat.Print("[Slappy & Grabby] pose record: still at the last one."); return; }
        var clean = new string(label.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').Take(40).ToArray());
        new PoseRecorder(clean.Length > 0 ? clean : "pose", scene, filesAhead, () => hands, () => DpsPoseActors().Select(a => a.Address)).Start();
    }

    /// <summary>One recording: made by the command, done with itself after 60 frames. Everything but the writing on the game's thread.</summary>
    internal sealed class PoseRecorder(string label, Scene scene, FilesAhead filesAhead, Func<HandHold?[]> held, Func<IEnumerable<nint>> gposeActors) {
        internal static PoseRecorder? Now { get; private set; }
        internal void Start() => Now = this;
        private const int Wanted = 60, MostActors = 8;
        private const double GiveUpAfter = 20;   // (seconds: the plugin off, a loading screen, nobody there)

        /// <summary>Someone recorded, and the skeleton they had: drawn anew, they aren't read any more.</summary>
        private readonly record struct Who(nint Address, nint Skeleton, nint[] Bones);

        private readonly double began = clock.Elapsed.TotalSeconds;
        private readonly PoseFile file = new() { Label = label, Build = $"{typeof(Plugin).Assembly.GetName().Version?.ToString(3)} {typeof(Plugin).Module.ModuleVersionId:N}" };
        private Who[] who = Array.Empty<Who>();
        private float[]? frame;   // (this frame's, once its first half is read)

        /// <summary>(Bone update) right before the hands are posed.</summary>
        internal void Before() {
            try {
                if(who.Length == 0) Choose();
                if(who.Length == 0) return;
                frame = new float[file.FrameLength];
                Read(PoseFile.Before);
            } catch(Exception ex) { Fail(ex); }
        }

        /// <summary>(Bone update) after the game's own: the bones as drawn.</summary>
        internal void Drawn() {
            try {
                if(frame != null) {
                    Read(PoseFile.Drawn);
                    file.Frames.Add(frame);
                    frame = null;
                }
                if(file.Frames.Count >= Wanted || clock.Elapsed.TotalSeconds - began > GiveUpAfter) Finish();
            } catch(Exception ex) { Fail(ex); }
        }

        private void Fail(Exception ex) {
            Now = null;
            RawLog.Error(ex, "[pose record] stopped");
            Chat.Print($"[Slappy & Grabby] pose record failed: {ex.Message}");
        }

        /// <summary>Who's recorded, from the first frame on: you, whoever your hands are on, everyone posed by us last frame, your target - in GPose everyone there.</summary>
        private unsafe void Choose() {
            if(SelfActor() is not { } me) return;
            var all = new List<nint> { me.Address };
            foreach(var hand in held()) if(hand != null) all.Add(hand.Actor);
            foreach(var d in scene.Dps) { all.Add(d.From); all.Add(d.On); }
            foreach(var c in scene.Carries) { all.Add(c.Carrier); all.Add(c.Carried); }
            all.AddRange(FollowedLast);
            if(Client.IsGPosing) all.AddRange(gposeActors());
            else if(Targets.Target is Dalamud.Game.ClientState.Objects.Types.ICharacter target) all.Add(target.Address);

            var chosen = new List<Who>();
            var actors = new List<PoseFile.Actor>();
            foreach(var address in all.Distinct()) {
                if(chosen.Count == MostActors) break;
                if(address == 0 || !Presence.Has(address)) continue;
                if(Pose(address, out var skeleton) == null || DrawnLalafell(address)) continue;
                var parts = new string[skeleton->PartialSkeletonCount][];
                var bones = new nint[parts.Length];
                for(var i = 0; i < parts.Length; i++) {
                    var pose = skeleton->PartialSkeletons[i].GetHavokPose(0);
                    parts[i] = Array.Empty<string>();
                    if(pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length is < 0 or > 4096) continue;
                    bones[i] = (nint)pose->Skeleton;
                    parts[i] = new string[pose->Skeleton->Bones.Length];
                    for(var b = 0; b < parts[i].Length; b++) parts[i][b] = pose->Skeleton->Bones[b].Name.String ?? string.Empty;
                }
                chosen.Add(new Who(address, (nint)skeleton, bones));
                actors.Add(new PoseFile.Actor(address == me.Address ? "self" : $"#{Presence.Place(address)}", parts));
            }
            file.Actors = actors.ToArray();
            who = chosen.ToArray();
        }

        private void Read(int stage) {
            for(var i = 0; i < who.Length; i++) ReadOne(who[i], file.Actors[i], frame.AsSpan(file.At(stage, i), file.Actors[i].Length));
        }

        /// <summary>Only what's there to be read, never brought in sync: that would change how others turn the bones after us. What can't be read isn't a number.</summary>
        private unsafe void ReadOne(in Who one, PoseFile.Actor actor, Span<float> into) {
            into.Fill(float.NaN);
            if(!Presence.Has(one.Address) || Pose(one.Address, out var skeleton) == null || (nint)skeleton != one.Skeleton) return;
            if(Root(one.Address, out var at, out var turn, out var scale)) Put(into, at, turn, scale);
            var next = PoseFile.Floats;
            for(var i = 0; i < actor.Parts.Length; i++) {
                var count = actor.Parts[i].Length;
                var pose = i < skeleton->PartialSkeletonCount ? skeleton->PartialSkeletons[i].GetHavokPose(0) : null;
                if(pose != null && pose->ModelInSync != 0 && (nint)pose->Skeleton == one.Bones[i] && pose->ModelPose.Length >= count)
                    for(var b = 0; b < count; b++) {
                        hkQsTransformf t = pose->ModelPose[b];
                        Put(into[(next + b * PoseFile.Floats)..], ToVector(t.Translation), TurnOf(t), ToVector(t.Scale));
                    }
                next += count * PoseFile.Floats;
            }
        }

        private static void Put(Span<float> into, Vector3 at, Quaternion turn, Vector3 scale) {
            (into[0], into[1], into[2]) = (at.X, at.Y, at.Z);
            (into[3], into[4], into[5], into[6]) = (turn.X, turn.Y, turn.Z, turn.W);
            (into[7], into[8], into[9]) = (scale.X, scale.Y, scale.Z);
        }

        private void Finish() {
            Now = null;
            if(file.Frames.Count < Wanted) { Tell($"pose record '{file.Label}': only {file.Frames.Count} of {Wanted} frames in {GiveUpAfter:0} s - nothing written. The plugin has to be on, and you in the world."); return; }
            var folder = Path.Combine(Interface.GetPluginConfigDirectory(), "poses");
            var name = $"{file.Label}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.pose";
            var done = $"pose record: {file.Frames.Count} frames of {who.Length} ({string.Join(", ", file.Actors.Select(a => a.Key))}) in poses\\{name}";
            _ = filesAhead.Later(() => {
                try {
                    Directory.CreateDirectory(folder);
                    file.Write(Path.Combine(folder, name));
                } catch(Exception ex) { done = $"pose record '{file.Label}': couldn't be written - {ex.Message}"; }
                if(!Background.Stopping.IsCancellationRequested) _ = Framework.RunOnFrameworkThread(() => Tell(done));   // (unloading: it'd come by when we're gone)
                return true;
            });
        }

        private static void Tell(string what) {
            RawLog.Information($"[{what}]");
            Chat.Print($"[Slappy & Grabby] {what}");
        }
    }
}
