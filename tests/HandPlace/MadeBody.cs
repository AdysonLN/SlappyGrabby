using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy.Tests;

/// <summary>A body to move about: the bones of ArmReach's rig, as large as asked, and moved as an idle or a dance would.</summary>
internal sealed class MadeBody {
    internal readonly PoseRig Rig;
    internal readonly MotionTransform[] Rest, Model;
    internal readonly float Size;

    internal MadeBody(float size) {
        Size = size;
        var lines = File.ReadLines(Path.Combine(Headless.Meta("Here"), "..", "ArmReach", "rig.txt")).Where(l => l.StartsWith("bone|")).Select(l => l.Split('|')).ToList();
        var order = lines.Select(l => l[1]).ToList();
        float[] Numbers(string s) => s.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        Rig = new("made", [.. lines.Select(l => {
            var (at, turn) = (Numbers(l[4]), Numbers(l[5]));
            return new RigBone(l[2], (short)order.IndexOf(l[3]), new(new Vector3(at[0], at[1], at[2]) * size, new(turn[0], turn[1], turn[2], turn[3]), Vector3.One));
        })]);
        var local = Rig.Bones.Select(b => b.Reference).ToArray();
        Rest = MotionMath.ModelSpace(Rig, local);
        Model = [.. Rest];
    }

    internal int Bone(string name) => Rig.Bones.ToList().FindIndex(b => b.Name == name);
    internal Vector3 At(string name) => Model[Bone(name)].Position;
    internal Quaternion Way(string name) => Model[Bone(name)].Rotation;

    /// <summary>A joint turned with all that hangs on it, in the model's space.</summary>
    internal static void Turn(PoseRig rig, MotionTransform[] model, int bone, Quaternion by) {
        var pivot = model[bone].Position;
        for(var b = bone; b < model.Length; b++) {
            var up = b;
            while(up > bone) up = rig.Bones[up].Parent;
            if(up == bone) model[b] = model[b] with { Position = pivot + Vector3.Transform(model[b].Position - pivot, by), Rotation = Quaternion.Normalize(by * model[b].Rotation) };
        }
    }
    internal void Turn(string bone, Quaternion by) => Turn(Rig, Model, Bone(bone), by);

    internal void Put(MotionTransform[] model, ReadOnlySpan<ReachMove> moves) {
        foreach(ref readonly var move in moves) if(move.Bone >= 0) Turn(Rig, model, move.Bone, move.Rotation);
    }
    internal Replay.Sample At(MotionTransform[] model, string bone) => new(model[Bone(bone)].Position, model[Bone(bone)].Rotation);

    internal static Quaternion Degrees(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);

    /// <summary>Breathing, leaning, twisting, the arms swinging: as the game has it at that time (seconds).</summary>
    internal void Move(float t) {
        Rest.CopyTo(Model, 0);
        Turn("j_sebo_a", Degrees(Vector3.UnitX, 8 * MathF.Sin(1.7f * t)) * Degrees(Vector3.UnitY, 12 * MathF.Sin(1.1f * t)));
        Turn("j_sebo_c", Degrees(Vector3.UnitZ, 6 * MathF.Sin(2.3f * t)));
        foreach(var (s, way) in new[] { ("l", 1), ("r", -1) }) {
            // (from out to the sides, as they rest, down to hang)
            Turn("j_ude_a_" + s, Degrees(Vector3.UnitX, way * 15 * MathF.Sin(3.1f * t)) * Degrees(Vector3.UnitZ, way * -(70 + 12 * MathF.Sin(1.3f * t))));
            Turn("j_ude_b_" + s, Degrees(Vector3.UnitX, -15 - 12 * MathF.Sin(2.6f * t)));
        }
    }
}
