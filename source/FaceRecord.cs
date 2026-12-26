using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using Dalamud.Game.ClientState.Objects.Types;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// /slappy face record (dev): your face and body - and your target's, if you've one - as the game's animations move
// them, written down 20 times a second while it's on (face_record.jsonl in the plugin's folder); again: stopped. Each
// face bone against the one it hangs on (its local turn, place and size), a handful of body bones in the character's own
// space, where each stands and faces, and the timelines playing on each slot (with their names). Read before anything
// of ours touches the bones; anyone in a DPS is left out.
internal sealed class FaceRecorder(Scene scene, Func<IGameObject?> selfActor) {
    private StreamWriter? faceRecord;
    private double faceRecordAt, faceRecordStarted;
    private long faceRecordFrames, faceRecordBytes;
    private readonly HashSet<ushort> faceRecordNamed = new();
    private const long FaceRecordMostBytes = 300L * 1024 * 1024;

    private string FaceRecordFile => Path.Combine(Interface.GetPluginConfigDirectory(), "face_record.jsonl");

    internal void FaceRecordCommand() {
        if(faceRecord == null) {
            try {
                faceRecord = new StreamWriter(FaceRecordFile, append: true, Encoding.UTF8, 1 << 16);
            } catch(Exception e) { Say($"[Slappy & Grabby] face record: couldn't open the file - {e.Message}"); return; }
            faceRecordSkeletons.Clear();
            faceRecordFrames = 0;
            faceRecordBytes = new FileInfo(FaceRecordFile).Length;
            faceRecordNamed.Clear();
            faceRecordStarted = clock.Elapsed.TotalSeconds;
            faceRecord.WriteLine("{\"session\":\"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\"}");
            Say("[Slappy & Grabby] face record on: your face and body - and your target's, if you've one - are written down 20 times a second. /slappy face record again: stop.");
            return;
        }
        FaceRecordStop($"{faceRecordFrames} frames written to face_record.jsonl in the plugin's folder.");
    }

    internal void CloseFaceRecord() {
        var record = faceRecord;
        faceRecord = null;
        // (Dispose flushes too, and closes the file even when that fails)
        record?.Dispose();
    }

    private void FaceRecordStop(string what) {
        try { CloseFaceRecord(); }
        catch(Exception e) { what = $"writing failed - {e.Message}"; }
        Say($"[Slappy & Grabby] face record off: {what}");
    }

    // (the body's bones noted with the face: where each is in the character's own space - turn and place)
    private static readonly string[] FaceRecordBody = {
        "n_hara", "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao", "j_asi_a_l", "j_asi_a_r", "j_asi_b_l", "j_asi_b_r",
        "j_te_l", "j_te_r", "iv_ochinko_a", "iv_ochinko_d", "iv_ochinko_f", "iv_omanko", "iv_koumon" };
    private readonly Dictionary<string, nint> faceRecordSkeletons = new();

    /// <summary>The bone update, first thing: your face and body as the game has them - and your target's, if you've
    /// one - 20 times a second.</summary>
    internal unsafe void FaceRecordFrame() {
        if(faceRecord == null || selfActor() is not { } me) return;
        var now = clock.Elapsed.TotalSeconds;
        if(now - faceRecordAt < 0.05) return;   // (20 a second)
        faceRecordAt = now;
        FaceRecordOne("me", me.Address, now);
        if(faceRecord == null) return;
        if(Targets.Target is { } target && target.Address != me.Address && target is Dalamud.Game.ClientState.Objects.Types.ICharacter) {
            FaceRecordOne("target", target.Address, now);
            if(faceRecord == null) return;
        }
        faceRecordFrames++;
        if(faceRecordBytes > FaceRecordMostBytes) FaceRecordStop($"the file's grown big ({faceRecordBytes / (1024 * 1024)} MB) - stopped. {faceRecordFrames} frames written.");
    }

    private unsafe void FaceRecordOne(string who, nint actor, double now) {
        if(faceRecord == null || DrawnLalafell(actor)) return;
        if(scene.Dps.Has(actor)) return;   // (posed by us)
        var pose = FacePose(actor);
        if(pose == null || pose->Skeleton == null) return;
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        if(count <= 0 || count > 1024) return;
        var parents = pose->Skeleton->ParentIndices;
        var sb = new StringBuilder(count * 100);
        if(!faceRecordSkeletons.TryGetValue(who, out var had) || had != (nint)pose->Skeleton) {
            // (a new face skeleton: its bones, what each hangs on, and its rest pose - once)
            sb.Append("{\"who\":\"").Append(who).Append("\",\"bones\":[");
            for(var i = 0; i < count; i++) sb.Append(i == 0 ? "" : ",").Append('"').Append(pose->Skeleton->Bones[i].Name.String ?? "").Append('"');
            sb.Append("],\"parents\":[");
            for(var i = 0; i < count; i++) sb.Append(i == 0 ? "" : ",").Append((int)parents[i]);
            sb.Append("],\"rest\":[");
            var rest = pose->Skeleton->ReferencePose;
            for(var i = 0; i < count; i++) {
                var r = i < rest.Length ? rest[i] : default;
                if(i > 0) sb.Append(',');
                AppendTransform(sb, new Vector3(r.Translation.X, r.Translation.Y, r.Translation.Z), new Quaternion(r.Rotation.X, r.Rotation.Y, r.Rotation.Z, r.Rotation.W), new Vector3(r.Scale.X, r.Scale.Y, r.Scale.Z));
            }
            sb.Append("],\"body\":[");
            for(var i = 0; i < FaceRecordBody.Length; i++) sb.Append(i == 0 ? "" : ",").Append('"').Append(FaceRecordBody[i]).Append('"');
            sb.Append("]}");
            Write(sb.ToString());
            if(faceRecord == null) return;
            faceRecordSkeletons[who] = (nint)pose->Skeleton;
            sb.Clear();
        }
        // (each face bone against the one it hangs on)
        var values = new float[count * 10];
        for(var i = 0; i < count; i++) {
            if(!PeekModel(pose, i, out var m)) return;
            var at = new Vector3(m.Translation.X, m.Translation.Y, m.Translation.Z);
            var turn = new Quaternion(m.Rotation.X, m.Rotation.Y, m.Rotation.Z, m.Rotation.W);
            var size = new Vector3(m.Scale.X, m.Scale.Y, m.Scale.Z);
            int parent = parents[i];
            if(parent >= 0 && parent < count && PeekModel(pose, parent, out var p)) {
                var pTurn = Quaternion.Conjugate(new Quaternion(p.Rotation.X, p.Rotation.Y, p.Rotation.Z, p.Rotation.W));
                var pSize = new Vector3(p.Scale.X, p.Scale.Y, p.Scale.Z);
                at = Vector3.Transform(at - new Vector3(p.Translation.X, p.Translation.Y, p.Translation.Z), pTurn);
                if(MathF.Abs(pSize.X) > 1e-5f && MathF.Abs(pSize.Y) > 1e-5f && MathF.Abs(pSize.Z) > 1e-5f) { at /= pSize; size /= pSize; }
                turn = Quaternion.Normalize(pTurn * turn);
            }
            var o = i * 10;
            values[o] = at.X; values[o + 1] = at.Y; values[o + 2] = at.Z;
            values[o + 3] = turn.X; values[o + 4] = turn.Y; values[o + 5] = turn.Z; values[o + 6] = turn.W;
            values[o + 7] = size.X; values[o + 8] = size.Y; values[o + 9] = size.Z;
        }
        // (what's playing: each slot's timeline - and, the first time one's seen, its name)
        var seq = &((GameCharacter*)actor)->Timeline.TimelineSequencer;
        var ids = seq->TimelineIds;
        sb.Append(string.Create(CultureInfo.InvariantCulture, $"{{\"who\":\"{who}\",\"t\":{now - faceRecordStarted:0.000},\"slots\":["));
        for(var s = 0; s < ids.Length; s++) sb.Append(s == 0 ? "" : ",").Append(ids[s]);
        sb.Append(']');
        var named = false;
        for(var s = 0; s < ids.Length; s++) {
            var id = ids[s];
            if(id == 0 || !faceRecordNamed.Add(id)) continue;
            var key = Data.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().GetRowOrDefault(id) is { } row ? row.Key.ExtractText() : string.Empty;
            sb.Append(named ? "," : ",\"keys\":{").Append('"').Append(id).Append("\":\"").Append(key.Replace("\"", "")).Append('"');
            named = true;
        }
        if(named) sb.Append('}');
        // (where they stand and face, in the world - the two of them against each other)
        if(Root(actor, out var rootAt, out var rootTurn, out var rootScale)) {
            var forward = Vector3.Transform(Vector3.UnitZ, rootTurn);
            sb.Append(string.Create(CultureInfo.InvariantCulture, $",\"root\":[{rootAt.X:0.####},{rootAt.Y:0.####},{rootAt.Z:0.####},{MathF.Atan2(forward.X, forward.Z):0.#####},{rootScale.Y:0.####}]"));
        }
        // (the body: each of its bones in the character's own space - place and turn; missing: nulls)
        var bodyPose = Pose(actor, out _);
        sb.Append(",\"b\":[");
        for(var k = 0; k < FaceRecordBody.Length; k++) {
            if(k > 0) sb.Append(',');
            var index = bodyPose == null ? -1 : BoneIndex(HandBody(actor), bodyPose, FaceRecordBody[k]);
            if(index < 0 || !PeekModel(bodyPose, index, out var bm)) { sb.Append("null"); continue; }
            var c = CultureInfo.InvariantCulture;
            sb.Append('[').Append(bm.Translation.X.ToString("0.#####", c)).Append(',').Append(bm.Translation.Y.ToString("0.#####", c)).Append(',').Append(bm.Translation.Z.ToString("0.#####", c)).Append(',')
              .Append(bm.Rotation.X.ToString("0.#####", c)).Append(',').Append(bm.Rotation.Y.ToString("0.#####", c)).Append(',').Append(bm.Rotation.Z.ToString("0.#####", c)).Append(',').Append(bm.Rotation.W.ToString("0.#####", c)).Append(']');
        }
        sb.Append("],\"p\":[");
        for(var k = 0; k < values.Length; k++) sb.Append(k == 0 ? "" : ",").Append(values[k].ToString("0.#####", CultureInfo.InvariantCulture));
        sb.Append("]}");
        Write(sb.ToString());

        void Write(string line) {
            try { faceRecord!.WriteLine(line); faceRecordBytes += line.Length + 2; }
            catch(Exception e) { FaceRecordStop($"writing failed - {e.Message}"); }
        }
    }

    internal static void AppendTransform(StringBuilder sb, Vector3 at, Quaternion turn, Vector3 size) {
        var c = CultureInfo.InvariantCulture;
        sb.Append('[').Append(at.X.ToString("0.#####", c)).Append(',').Append(at.Y.ToString("0.#####", c)).Append(',').Append(at.Z.ToString("0.#####", c)).Append(',')
          .Append(turn.X.ToString("0.#####", c)).Append(',').Append(turn.Y.ToString("0.#####", c)).Append(',').Append(turn.Z.ToString("0.#####", c)).Append(',').Append(turn.W.ToString("0.#####", c)).Append(',')
          .Append(size.X.ToString("0.#####", c)).Append(',').Append(size.Y.ToString("0.#####", c)).Append(',').Append(size.Z.ToString("0.#####", c)).Append(']');
    }
}
