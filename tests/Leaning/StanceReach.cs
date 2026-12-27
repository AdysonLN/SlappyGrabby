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

    private static void HandDrag() {
        var two = new Two();
        h["GrabCrouchOn"] = true;
        var body = h.Call("HandBody", Me.Address)!;
        var pose = Pointer.Box(two.Mine.Pose, typeof(hkaPose*));
        var hands = (Array)h.Get(Headless.OwnHands)!;
        var hold = Headless.New("HandHold", ("Actor", Pal.Address), ("Zone", -1));
        hands.SetValue(hold, 0);
        MotionTransform[] scratch = [];
        var standing = ReadLegs(body, two.Mine.Pose, false, ref scratch).Frame;
        Vector3 Bone(string name) => scratch[Enumerable.Range(0, scratch.Length).First(i => two.Mine.Pose->Skeleton->Bones[i].Name.String == name)].Position;
        var elbow = Bone("j_ude_b_l");
        var radius = .9f * (Vector3.Distance(Bone("j_ude_a_l"), elbow) + Vector3.Distance(elbow, Bone("j_te_l")) + .07f);
        var bounds = new ReachBounds(0);
        ReachState old = default, last = default;
        var oldMiss = 0f;
        var firstMiss = 0f;
        int before = 0, after = 0;
        two.Go(601, t => {
            var spot = At(0, .8f, .35f + .001f * t.Frame);
            var goal = new ReachGoal(ReachPoint.LeftHand, spot - Here, Radius: radius);
            var frame = standing(MotionTransform.Identity, 1);
            Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];
            Span<ReachMiss> ends = stackalloc ReachMiss[1];
            // The old hand rule on the same upright body. The target stays beyond the knee stop.
            var trial = old.Posture is { } kept ? ApeReach.SolvePosture(frame, [goal], bounds, kept, moves, ends, old) : default;
            if(!trial.Found || trial.Remaining.Length() > .002f) {
                var previous = oldMiss <= .002f ? new ReachState(old.LeftPole, old.RightPole) : old;
                var fresh = ApeReach.Solve(frame, [goal], bounds, moves, ends, previous);
                if(fresh.Found && fresh.Remaining.Length() <= .25f) {
                    if(old.Posture != null && old.Posture != fresh.Next.Posture) before++;
                    old = fresh.Next;
                    oldMiss = fresh.Remaining.Length();
                }
            } else oldMiss = trial.Remaining.Length();

            Headless.Set(hold, "SurfaceWorld", spot);
            h.Call("stances.HandsLegs", Me.Address, body, pose, hands, Here, Quaternion.Identity, Vector3.One);
            var stance = h.Call("scene.Stances.Of", Me.Address)!;
            var now = (ReachState)Headless.Field(stance.GetType(), "Choice")!.GetValue(stance)!;
            if(last.Posture is { } was && was != now.Posture) {
                if(after == 0) firstMiss = ApeReach.SolvePosture(frame, [goal], bounds, was, moves, ends, last).Remaining.Length();
                after++;
            }
            last = now;
        });
        Check("a hand dragged 60 cm in ten seconds", after > 0 && after <= before && firstMiss > .022f,
            $"posture changes before {before}, after {after}, first changed at {firstMiss * 1000:F1} mm short");
    }

    private static void RecordingHeaders() {
        var root = Directory.CreateTempSubdirectory();
        try {
            var bad = root.CreateSubdirectory("broken").FullName;
            var good = root.CreateSubdirectory("next").FullName;
            File.WriteAllText(Path.Combine(bad, "header.json"), "{}");
            File.WriteAllText(Path.Combine(good, "header.json"), """
                {"format":"linkik-fixture","version":1,"label":"next","writer":{"name":"test","version":"1"},
                 "startedUtc":"2026-01-01T00:00:00Z","frames":0,"seconds":0,"stopReason":"stopped",
                 "caps":{"seconds":1,"megabytes":1,"hit":false},"bodies":[],"files":["frames.jsonl"]}
                """);
            File.WriteAllText(Path.Combine(good, "frames.jsonl"), "");
            List<string> paths = [bad, good];
            using var log = new StringWriter();
            var seen = LegRecordings(paths, log).Select(f => f.Folder).ToArray();
            Check("a bad header is named and skipped for all postures", seen.SequenceEqual([good]) && paths.SequenceEqual([good]) &&
                log.ToString().Contains("broken"), log.ToString());
        } finally { root.Delete(true); }
    }

    // Keep the order of the reference file. A bad header need only be reported on the first posture.
    private static IEnumerable<Fixture> LegRecordings(List<string> paths, TextWriter log) {
        foreach(var path in paths.ToArray()) {
            Fixture recording;
            try { recording = Fixture.Load(path); }
            catch(FixtureException e) when(e.Message.StartsWith("header.json:", StringComparison.Ordinal)) {
                log.WriteLine($"Skipping {Path.GetFileName(Path.TrimEndingDirectorySeparator(path))}: {e.Message}");
                paths.Remove(path);
                continue;
            }
            using(recording) yield return recording;
        }
        if(paths.Count == 0) throw new InvalidDataException("no readable recordings");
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
        List<string> recordings = File.Exists(Path.Combine(folder, "header.json")) ? [folder] :
            Directory.GetDirectories(folder).Where(d => File.Exists(Path.Combine(d, "header.json"))).Order(StringComparer.Ordinal).ToList();
        foreach(var (name, posture, wheel) in new (string, ReachPosture, float)[] {
            ("tiptoe", new(Rise: .055f), 0), ("squat", new(Drop: .28f), 0), ("upright kneel", new(Sit: 0, KneeAhead: .12f), 0),
            ("full sit", new(Sit: 68 * MathF.PI / 180, KneeAhead: .12f), 0),
            ("wheel squat", default, 1f), ("wheel sit", new(Sit: 0), 1.4f), ("wheel to the knees and back up", new(Sit: 0), WheelCourse)
        }) {
            var errors = new LegErrors();
            foreach(var recording in LegRecordings(recordings, Console.Error)) {
                foreach(var actor in recording.Bodies) {
                    var key = $"{recording.Header.StartedUtc} {actor.Gen} {actor.Entry.RigHash} {name}";
                    write?.Write(key);
                    if(read != null && read.ReadString() != key) throw new InvalidDataException("different recording or posture");
                    Replay(actor, name, posture, wheel, read, write, errors);
                }
            }
            if(!before) errors.Report(name);
        }
        if(read != null && read.BaseStream.Position != read.BaseStream.Length) throw new InvalidDataException("unused reference frames");
        return failed == 0 ? 0 : 1;
    }

    // Down to the knees and back up as somebody turns the wheel, a notch every four frames.
    private const float WheelCourse = -1f;
    private static (List<float> Levels, int Up) Course(int each = 4) {
        var turn = Headless.Kind("Crouching")!.GetMethod("Wheel", Headless.Any)!;
        var levels = new List<float>();
        var level = 0f;
        void Turn(float by, int frames) {
            level = (float)turn.Invoke(null, [level, by])!;
            levels.AddRange(Enumerable.Repeat(level, frames));
        }
        while(level < 1.149f) Turn(.05f, each);
        levels.AddRange(Enumerable.Repeat(level, 2 * KneelFrames));
        var up = levels.Count;
        while(level > .001f) Turn(-.05f, each);
        levels.AddRange(Enumerable.Repeat(0f, 2 * KneelFrames));
        return (levels, up);
    }

    private sealed class LegErrors {
        internal readonly List<float> Hips = [], Knees = [], Upper = [];
        internal float Slip, Floor, Jump, OldJump;
        internal readonly List<Vector3> NewHips = [], OldHips = [], NewKnees = [], OldKnees = [], NewSpread = [], OldSpread = [];
        internal string Where = "";

        internal static string MiddleAndWorst(List<float> mm) {
            mm.Sort();
            return $"{(mm[(mm.Count - 1) / 2] + mm[mm.Count / 2]) / 2:F2} / {mm[^1]:F2}";
        }

        internal void Report(string name) {
            Console.WriteLine($"{name}, median / worst mm, hips {MiddleAndWorst(Hips)}, knees {MiddleAndWorst(Knees)}, foot {Slip:F2}, floor {Floor:F2}, step {Jump:F2} {Where}");
            static Vector3 Mean(List<Vector3> all) => 1000 * all.Aggregate(Vector3.Zero, (a, b) => a + b) / Math.Max(1, all.Count);
            Console.WriteLine($"    settled, from the animation (right, up, ahead): hips new {Mean(NewHips):F0} old {Mean(OldHips):F0}, knees new {Mean(NewKnees):F0} old {Mean(OldKnees):F0}; left knee from the right one new {Mean(NewSpread):F0} old {Mean(OldSpread):F0}; old's worst step of these three {OldJump:F1}");
            static string Most(List<Vector3> all) => FormattableString.Invariant($"{1000 * all.Max(v => MathF.Abs(v.X)):F0} mm across and {1000 * all.Max(v => MathF.Abs(v.Z)):F0} ahead");
            Console.WriteLine($"    settled, one knee from the other at most {Most(NewSpread)}, was {Most(OldSpread)}; chest and head from the old, median / worst {MiddleAndWorst(Upper)}");
            Check(name, Slip <= 1 && Floor <= 2 && Jump <= 40, "foot, knee or step outside tolerance");
        }
    }

    private static hkQsTransformf Recorded(FixtureTransform t) {
        var bone = Figure.Bone(t.T, t.R);
        (bone.Scale.X, bone.Scale.Y, bone.Scale.Z) = (t.S.X, t.S.Y, t.S.Z);
        return bone;
    }

    private static void Replay(FixtureBody actor, string name, ReachPosture posture, float wheel, BinaryReader? read, BinaryWriter? write, LegErrors errors) {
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
        var oldLast = new Vector3[3];
        var touched = new HashSet<int>();
        var slot = actor.SlotOf("in");
        h.Call("stances.Take", Me.Address);
        h.Put("stances.legStandDrop", Me.Address, 0f);
        object Legs(float level) => Headless.Kind("Crouching")!.GetMethod("Legs", Headless.Any)!.Invoke(null, [level])!;
        object Aim(object legs) => Headless.New("Stances+LegAim", ("Asked", true), ("W", 1f), ("Posture", legs));
        var aim = Aim(wheel > 0 ? Legs(wheel) : Headless.New("KissLegs", ("Ok", true), ("Kneel", posture.Sit.HasValue), ("Drop", posture.Drop - posture.Rise),
                ("Sit", posture.Sit ?? 0f), ("KneeZ", posture.KneeAhead)));
        var (levels, up) = wheel == WheelCourse ? Course() : default;
        // A short recording goes back and forth so the knees have time to settle without a jump at the join.
        int end = actor.Loaded - 1;
        if(end < 1) throw new InvalidDataException("no movement to compare");
        var frames = levels?.Count ?? Math.Max(actor.Loaded, posture.Sit.HasValue ? KneelFrames + 1 : 60);
        var settledFrom = levels != null ? up - 20 : Math.Max(frames * 2 / 3, posture.Sit.HasValue ? KneelFrames : 0);
        var settledTo = levels != null ? up : frames;
        for(int tick = 0; tick < frames; tick++) {
            int i = end - Math.Abs(end - tick % (2 * end));
            var record = actor.Record(i);
            if(!record.Has("in") || !record.InSync("in")) throw new InvalidDataException($"unreadable pose at {i}");
            var root = record.Root(slot);
            for(int j = 0; j < bones.Length; j++) pose->ModelPose.Data[j] = Recorded(record.Bone(slot, j));
            touched.Clear();
            h["renderFrame"] = tick + 1;
            var level = levels?[tick] ?? 0f;
            if(levels != null) {
                Crouch(level);
                aim = level > .001f ? Aim(Legs(level)) : Headless.New("Stances+LegAim");
            }
            // (up again: nothing left to do)
            var posed = (bool)h.Call("stances.KissLegsApply", Me.Address, body, pointer, bones.Length, unit, aim, touched, null)! && touched.Count > 0;
            if(!posed && !(tick > up && levels != null && level == 0f))
                throw new InvalidDataException($"{name} frame {i}, no stance");
            write?.Write(i);
            if(read != null && read.ReadInt32() != i) throw new InvalidDataException("different frames");
            var transfer = read != null && posture.Sit.HasValue && h.Call("scene.Stances.Of", Me.Address) != null ? StanceValue(Me.Address, "Transfer") : 0f;
            var settled = tick >= settledFrom && tick < settledTo;
            for(var j = 0; j < watch.Length; j++) {
                var at = root.Apply(Position(pose->ModelPose[indices[j]]));
                if(!float.IsFinite(at.LengthSquared())) throw new InvalidDataException($"{name} frame {i}, {watch[j]}");
                if(write != null) {
                    if(j < 3 || watch[j] is "j_sebo_c" or "j_kao") { write.Write(at.X); write.Write(at.Y); write.Write(at.Z); }
                    continue;
                }
                var animated = root.Apply(record.Bone(slot, indices[j]).T);
                if(j < 3) {
                    var was = new Vector3(read!.ReadSingle(), read.ReadSingle(), read.ReadSingle());
                    (j == 0 ? errors.Hips : errors.Knees).Add(1000 * Vector3.Distance(at, was));
                    var back = Quaternion.Inverse(root.R);
                    if(settled) {
                        (j == 0 ? errors.NewHips : errors.NewKnees).Add(Vector3.Transform(at - animated, back));
                        (j == 0 ? errors.OldHips : errors.OldKnees).Add(Vector3.Transform(was - animated, back));
                    }
                    if(tick > 0) errors.OldJump = MathF.Max(errors.OldJump, 1000 * (Vector3.Distance(was, oldLast[j]) - Vector3.Distance(animated, idle[j])));
                    oldLast[j] = was;
                    if(j == 2 && settled) {
                        errors.NewSpread.Add(Vector3.Transform(last[1] - at, back));
                        errors.OldSpread.Add(Vector3.Transform(oldLast[1] - was, back));
                    }
                }
                else if(watch[j] is "j_sebo_c" or "j_kao") {
                    var was = new Vector3(read!.ReadSingle(), read.ReadSingle(), read.ReadSingle());
                    if(settled) errors.Upper.Add(1000 * Vector3.Distance(at, was));
                }
                if(transfer <= .5f && (j is 5 or 6 || j is 3 or 4 && posture.Rise == 0))
                    errors.Slip = MathF.Max(errors.Slip, 1000 * Vector3.Distance(at, animated));
                if(transfer >= .5f && j is 1 or 2)
                    errors.Floor = MathF.Max(errors.Floor, 1000 * MathF.Abs(at.Y - root.T.Y - .055f * unit * root.S.Y));
                var extra = 1000 * (Vector3.Distance(at, last[j]) - Vector3.Distance(animated, idle[j]));
                if(tick > 0 && extra > errors.Jump) { errors.Jump = extra; errors.Where = $"{watch[j]} frame {i}, {tick - up} after the turn"; }
                (last[j], idle[j]) = (at, animated);
            }
        }
    }
}
