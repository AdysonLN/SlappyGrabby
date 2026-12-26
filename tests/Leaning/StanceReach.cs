using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Ape.Fixtures;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using ApeReach = Ape.Posing.BodyReach;

namespace GrabbySlappy.Tests;

internal static unsafe partial class Program {
    // A frame and a span can't go through Invoke.
    private delegate ReachFrame FrameOf(MotionTransform root, float unit, FootTarget? left = null, FootTarget? right = null);
    private delegate void PutMoves(ReadOnlySpan<ReachMove> moves, HashSet<int> touched);

    private static (FrameOf Frame, PutMoves Put) ReadLegs(object body, hkaPose* pose, bool copy, ref MotionTransform[] scratch) {
        var type = Headless.Kind("StanceReach")!;
        object[] args = [body, Headless.View(Pointer.Box(pose, typeof(hkaPose*)), copy), scratch];
        var read = type.GetMethod("Read", Headless.Any)!.Invoke(null, args)!;
        scratch = (MotionTransform[])args[2];
        return (type.GetMethod("Frame", Headless.Any)!.CreateDelegate<FrameOf>(read), type.GetMethod("Put", Headless.Any)!.CreateDelegate<PutMoves>(read));
    }

    private static Vector3 Position(in hkQsTransformf t) => new(t.Translation.X, t.Translation.Y, t.Translation.Z);
    private static Quaternion Turn(in hkQsTransformf t) => new(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);

    private static void TrialLegs() {
        const float unit = 1.15f;
        var figure = new Figure(Me, default, unit, whole: true);
        var body = Headless.New("Body");
        var pose = figure.Pose;
        var count = pose->ModelPose.Length;
        int Bone(string name) => Enumerable.Range(0, count).First(i => pose->Skeleton->Bones[i].Name.String == name);
        int hips = Bone("n_hara"), head = Bone("j_kao"), ankle = Bone("j_asi_d_l");
        var root = new MotionTransform(new(1, 2, -3), Quaternion.CreateFromAxisAngle(Vector3.UnitY, .8f), new(.9f, 1.1f, 1.2f));
        Vector3 World(Vector3 at) => root.Position + Vector3.Transform(at * root.Scale, root.Rotation);
        var bounds = new ReachBounds(root.Position.Y, Rise: .055f);
        var goal = new ReachGoal(ReachPoint.HeadPoint, World(new(.1f, .65f, .4f)), new(0, -.03f, .09f));
        var live = new Span<hkQsTransformf>(pose->ModelPose.Data, count);
        var start = live.ToArray();
        var copy = *pose;
        hkQsTransformf* bones = stackalloc hkQsTransformf[count];
        copy.ModelPose.Data = bones;
        var trial = new Span<hkQsTransformf>(bones, count);
        MotionTransform[] first = [], second = [];
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];
        Span<ReachMiss> ends = stackalloc ReachMiss[3];
        var foot = new FootTarget(World(Position(start[ankle]) - .025f * Vector3.UnitZ), root.Rotation * Turn(start[ankle]));
        foreach(var posture in new ReachPosture?[] { null, new(Drop: .24f), new(Sit: .72f, KneeAhead: .12f), new(Rise: .04f) }) {
            start.CopyTo(live);
            start.CopyTo(trial);
            var tried = ReadLegs(body, &copy, true, ref first);
            var drawn = ReadLegs(body, pose, false, ref second);
            var frame = tried.Frame(root, unit, foot);
            var result = posture is { } one ? ApeReach.SolvePosture(frame, [goal], bounds, one, moves, ends) :
                ApeReach.Solve(frame, [goal], bounds, moves, ends);
            if(!result.Found) throw new InvalidDataException($"no trial for {posture}");
            var chosen = posture ?? result.Next.Posture!.Value;
            tried.Put(moves[..result.MoveCount], []);
            var alone = MemoryMarshal.AsBytes(live).SequenceEqual(MemoryMarshal.AsBytes(start.AsSpan()));
            var glide = default(ReachGlide);
            var shown = ApeReach.Glide(drawn.Frame(root, unit, foot), [goal], bounds, chosen, 1, moves, ends, ref glide);
            var touched = new HashSet<int>();
            drawn.Put(moves[..shown.MoveCount], touched);
            var lips = World(Position(live[head]) + Vector3.Transform(goal.Offset, Turn(live[head])));
            Check($"a stance tried and drawn, {chosen}", alone && shown.Found && touched.Contains(head) &&
                MemoryMarshal.AsBytes(live).SequenceEqual(MemoryMarshal.AsBytes(trial)) &&
                Vector3.Distance(World(Position(live[hips])), result.Hips) < .0001f && Vector3.Distance(lips, ends[0].At) < .0001f &&
                (chosen.Drop <= 0 || Vector3.Distance(World(Position(live[ankle])), foot.At) < .001f),
                $"hips {result.Hips}, lips {lips}, expected {ends[0].At}");
        }

        foreach(var bad in new[] { "j_asi_d_l", "j_asi_e_l" }) {
            figure.Stand();
            figure.Unreadable(bad);
            var one = ReadLegs(body, pose, false, ref second);
            var frame = one.Frame(root, unit, foot);
            var result = ApeReach.SolvePosture(frame, [new(ReachPoint.Hips, root.Position)], bounds, new(Drop: .24f), moves, ends);
            one.Put(moves[..result.MoveCount], []);
            var left = Bone("j_asi_a_l");
            var right = Bone("j_asi_a_r");
            Check($"unreadable {bad} leaves only its own leg straight", result.Found && frame.Left == null && Turn(live[left]) == Turn(start[left]) &&
                MathF.Abs(Quaternion.Dot(Turn(live[right]), Turn(start[right]))) < .99f, $"left {Turn(live[left])}, right {Turn(live[right])}");
        }
    }

    // legs-before <old dll> <recording or parent folder> <new file>   the old stance on every incoming pose
    // legs                 <same folder>               <same file>   the same requests through APE
    private static int RecordedLegs(string folder, string file, bool before) {
        h = Headless.Start();
        Headless.Around(Me);
        _ = new Figure(Me, default);
        h["lastDt"] = Dt;
        h["inBoneUpdate"] = true;
        using var write = before ? new BinaryWriter(File.Open(file, FileMode.CreateNew)) : null;
        using var read = before ? null : new BinaryReader(File.OpenRead(file));
        var recordings = File.Exists(Path.Combine(folder, "header.json")) ? new[] { folder } :
            Directory.GetDirectories(folder).Where(d => File.Exists(Path.Combine(d, "header.json"))).Order(StringComparer.Ordinal).ToArray();
        if(recordings.Length == 0) throw new InvalidDataException("no recordings");
        foreach(var (name, posture) in new (string, ReachPosture)[] {
            ("tiptoe", new(Rise: .055f)), ("squat", new(Drop: .28f)), ("upright kneel", new(Sit: 0, KneeAhead: .12f)),
            ("full sit", new(Sit: 68 * MathF.PI / 180, KneeAhead: .12f))
        }) {
            var errors = new LegErrors();
            foreach(var path in recordings) {
                using var recording = Fixture.Load(path);
                foreach(var actor in recording.Bodies) {
                    var key = $"{recording.Header.StartedUtc} {actor.Gen} {actor.Entry.RigHash} {name}";
                    write?.Write(key);
                    if(read != null && read.ReadString() != key) throw new InvalidDataException("different recording or posture");
                    Replay(actor, name, posture, read, write, errors);
                }
            }
            if(!before) errors.Report(name);
        }
        if(read != null && read.BaseStream.Position != read.BaseStream.Length) throw new InvalidDataException("unused reference frames");
        return failed == 0 ? 0 : 1;
    }

    private sealed class LegErrors {
        internal readonly List<float> Hips = [], Knees = [];
        internal float Slip, Floor, Jump;
        internal string Where = "";

        private static string MiddleAndWorst(List<float> mm) {
            mm.Sort();
            return $"{(mm[(mm.Count - 1) / 2] + mm[mm.Count / 2]) / 2:F2} / {mm[^1]:F2}";
        }

        internal void Report(string name) {
            Console.WriteLine($"{name}, median / worst mm, hips {MiddleAndWorst(Hips)}, knees {MiddleAndWorst(Knees)}, foot {Slip:F2}, floor {Floor:F2}, step {Jump:F2} {Where}");
            Check(name, Slip <= 1 && Floor <= 2 && Jump <= 40, "foot, knee or step outside tolerance");
        }
    }

    private static hkQsTransformf Recorded(FixtureTransform t) {
        var bone = Figure.Bone(t.T, t.R);
        (bone.Scale.X, bone.Scale.Y, bone.Scale.Z) = (t.S.X, t.S.Y, t.S.Z);
        return bone;
    }

    private static void Replay(FixtureBody actor, string name, ReachPosture posture, BinaryReader? read, BinaryWriter? write, LegErrors errors) {
        var bones = actor.Bones.Take(actor.MainBones).ToArray();
        var pose = (hkaPose*)Figure.Make(bones.Select(b => (b.Name, b.Parent, Vector3.Zero, Quaternion.Identity)).ToArray()).Pose;
        for(var i = 0; i < bones.Length; i++) pose->Skeleton->ReferencePose.Data[i] = Recorded(bones[i].Local!.Value);
        var body = Headless.New("Body");
        var pointer = Pointer.Box(pose, typeof(hkaPose*));
        var unit = (float)Headless.Kind("Leaning")!.GetMethod("KissUnit", Headless.Any)!.Invoke(null, [body, pointer, bones.Length])!;
        var watch = new[] { "n_hara", "j_asi_b_l", "j_asi_b_r", "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r",
            "j_kosi", "j_asi_a_l", "j_asi_a_r", "j_asi_c_l", "j_asi_c_r", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao" };
        var indices = watch.Select(n => Array.FindIndex(bones, b => b.Name == n)).ToArray();
        if(indices.Contains(-1)) throw new InvalidDataException("incomplete skeleton");
        var last = new Vector3[watch.Length];
        var idle = new Vector3[watch.Length];
        var touched = new HashSet<int>();
        var slot = actor.SlotOf("in");
        var glide = default(ReachGlide);
        MotionTransform[] scratch = [];
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];
        Span<ReachMiss> misses = stackalloc ReachMiss[3];
        object? aim = null;
        if(write != null) {
            h.Call("stances.Take", Me.Address);
            h.Put("stances.legStandDrop", Me.Address, 0f);
            var legs = Headless.New("KissLegs", ("Ok", true), ("Kneel", posture.Sit.HasValue), ("Drop", posture.Drop - posture.Rise),
                ("Sit", posture.Sit ?? 0f), ("KneeZ", posture.KneeAhead));
            aim = Headless.New("Stances+LegAim", ("Asked", true), ("W", 1f), ("Posture", legs));
        }
        // A short recording goes back and forth so the knees have time to settle without a jump at the join.
        int end = actor.Loaded - 1;
        if(end < 1) throw new InvalidDataException("no movement to compare");
        for(int tick = 0; tick < Math.Max(actor.Loaded, 60); tick++) {
            int i = end - Math.Abs(end - tick % (2 * end));
            var record = actor.Record(i);
            if(!record.Has("in") || !record.InSync("in")) throw new InvalidDataException($"unreadable pose at {i}");
            var root = record.Root(slot);
            for(int j = 0; j < bones.Length; j++) pose->ModelPose.Data[j] = Recorded(record.Bone(slot, j));
            touched.Clear();
            if(write != null) {
                h["renderFrame"] = tick + 1;
                if(!(bool)h.Call("stances.KissLegsApply", Me.Address, body, pointer, bones.Length, unit, aim, touched, null)! || touched.Count == 0)
                    throw new InvalidDataException($"{name} frame {i}, no old stance");
                write.Write(i);
            } else {
                if(read!.ReadInt32() != i) throw new InvalidDataException("different frames");
                var reach = ReadLegs(body, pose, false, ref scratch);
                var frame = reach.Frame(new(root.T, root.R, root.S), unit);
                if(!frame.Valid) throw new InvalidDataException($"{name} frame {i}, unreadable legs");
                var goal = new ReachGoal(ReachPoint.Hips, root.Apply(frame.Model[indices[0]].Position));
                var shown = ApeReach.Glide(frame, [goal], new(root.T.Y, Rise: .055f), posture, Dt / (posture.Sit.HasValue ? .9f : .5f), moves, misses, ref glide);
                if(!shown.Found) throw new InvalidDataException($"{name} frame {i}, no stance");
                reach.Put(moves[..shown.MoveCount], touched);
            }
            for(var j = 0; j < watch.Length; j++) {
                var at = root.Apply(Position(pose->ModelPose[indices[j]]));
                if(!float.IsFinite(at.LengthSquared())) throw new InvalidDataException($"{name} frame {i}, {watch[j]}");
                if(write != null) {
                    if(j < 3) { write.Write(at.X); write.Write(at.Y); write.Write(at.Z); }
                    continue;
                }
                if(j < 3) (j == 0 ? errors.Hips : errors.Knees).Add(1000 * Vector3.Distance(at, new(read!.ReadSingle(), read.ReadSingle(), read.ReadSingle())));
                var animated = root.Apply(record.Bone(slot, indices[j]).T);
                if((posture.Sit == null || glide.Progress <= .5f) && (j is 5 or 6 || j is 3 or 4 && posture.Rise == 0))
                    errors.Slip = MathF.Max(errors.Slip, 1000 * Vector3.Distance(at, animated));
                if(posture.Sit != null && glide.Progress >= .5f && j is 1 or 2)
                    errors.Floor = MathF.Max(errors.Floor, 1000 * MathF.Abs(at.Y - root.T.Y - .055f * unit * root.S.Y));
                var extra = 1000 * (Vector3.Distance(at, last[j]) - Vector3.Distance(animated, idle[j]));
                if(tick > 0 && extra > errors.Jump) { errors.Jump = extra; errors.Where = $"{watch[j]} frame {i}"; }
                (last[j], idle[j]) = (at, animated);
            }
        }
    }
}
