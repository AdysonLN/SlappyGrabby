using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Expression capture (dev): your face as posed now - by a posing tool, say - each face bone's change from its rest pose
// (the same kind of pose the reactive faces are made of: a move, a turn on top of the rest turn, a size against the rest
// size). Taken in the bone update, so it's the face as it's drawn; written to expressions/<name>.json in the plugin's
// folder. Customize+ off for it: its sizes and moves would be taken as part of the expression.
internal sealed class ExpressionCapture(Func<IGameObject?> selfActor, Func<nint, bool> facePosed) {
    private volatile string? expressionCaptureAsk;
    private string ExpressionFolder => Path.Combine(Interface.GetPluginConfigDirectory(), "expressions");

    internal void Ask(string name) => expressionCaptureAsk = string.IsNullOrWhiteSpace(name) ? "expression" : name.Trim();

    /// <summary>From the bone update: a capture asked for - taken now.</summary>
    internal unsafe void ExpressionCaptureNow() {
        if(expressionCaptureAsk is not { } name) return;
        expressionCaptureAsk = null;
        if(selfActor() is not { } self) { Say("[Slappy & Grabby] capture: no character."); return; }
        if(facePosed(self.Address)) { Say("[Slappy & Grabby] capture: a DPS face is on you right now - stop the DPS first."); return; }
        var pose = FacePose(self.Address);
        if(pose == null || pose->Skeleton == null) { Say("[Slappy & Grabby] capture: no face found."); return; }
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), pose->Skeleton->ReferencePose.Length);
        if(count <= 0 || count > 1024) return;
        var parents = pose->Skeleton->ParentIndices;
        var sb = new StringBuilder();
        sb.Append("{\"name\":").Append(System.Text.Json.JsonSerializer.Serialize(name)).Append(",\"bones\":[\n");
        var written = 0;
        string F(float v) => v.ToString("0.00000", CultureInfo.InvariantCulture);
        for(var i = 0; i < count; i++) {
            int p = parents[i];
            if(p < 0 || p >= i) continue;
            var boneName = pose->Skeleton->Bones[i].Name.String;
            if(boneName == null || boneName == "j_kao") continue;
            var (at, turn, size) = Relative(pose->ModelPose[p], pose->ModelPose[i]);
            var rest = pose->Skeleton->ReferencePose[i];
            var restSize = ToVector(rest.Scale);
            var move = at - ToVector(rest.Translation);
            var delta = Quaternion.Normalize(Quaternion.Inverse(TurnOf(rest)) * turn);
            var scale = new Vector3(restSize.X != 0 ? size.X / restSize.X : 1f, restSize.Y != 0 ? size.Y / restSize.Y : 1f, restSize.Z != 0 ? size.Z / restSize.Z : 1f);
            // (unchanged from rest: left out)
            if(move.Length() < 0.00005f && MathF.Abs(delta.W) > 0.99999f && Vector3.Distance(scale, Vector3.One) < 0.001f) continue;
            if(written > 0) sb.Append(",\n");
            sb.Append("  {\"bone\":\"").Append(boneName).Append("\",\"move\":[").Append(F(move.X)).Append(',').Append(F(move.Y)).Append(',').Append(F(move.Z))
              .Append("],\"turn\":[").Append(F(delta.X)).Append(',').Append(F(delta.Y)).Append(',').Append(F(delta.Z)).Append(',').Append(F(delta.W))
              .Append("],\"size\":[").Append(F(scale.X)).Append(',').Append(F(scale.Y)).Append(',').Append(F(scale.Z)).Append("]}");
            written++;
        }
        sb.Append("\n]}\n");
        try {
            Directory.CreateDirectory(ExpressionFolder);
            var safe = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim();
            if(safe.Length == 0) safe = "expression";
            var path = Path.Combine(ExpressionFolder, safe + ".json");
            File.WriteAllText(path, sb.ToString());
            Say($"[Slappy & Grabby] expression \"{safe}\" captured: {written} face bones.");
        } catch(Exception ex) { Say($"[Slappy & Grabby] capture failed: {ex.Message}"); }
    }
}
