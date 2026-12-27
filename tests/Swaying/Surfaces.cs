using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Ape.Fixtures;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy.Tests;

internal static partial class Program {
    // surfaces-before <old dll> <recording or parent folder> <new file>
    // surfaces                  <same folder>               <same file>
    private enum Request { Table, BothHands, Wall, TurnBack, Kneel, FootByHand, Sway, SwayAtTable, Caffeine, Seated }

    private static int RecordedSurfaces(string folder, string file, bool before) {
        string[] recordings = File.Exists(Path.Combine(folder, "header.json")) ? [folder] :
            Directory.GetDirectories(folder).Where(d => File.Exists(Path.Combine(d, "header.json"))).Order(StringComparer.Ordinal).ToArray();
        if(recordings.Length == 0) throw new InvalidDataException("no recordings");
        using var write = before ? new BinaryWriter(File.Open(file, FileMode.CreateNew)) : null;
        using var read = before ? null : new BinaryReader(File.OpenRead(file));
        const string format = "surfaces 2";
        write?.Write(format);
        if(read != null && read.ReadString() != format) throw new InvalidDataException("run surfaces-before again to include the planted feet and largest steps");
        var errors = Enum.GetValues<Request>().ToDictionary(ask => ask, _ => new Differences());
        var bodies = 0;
        foreach(var path in recordings) {
            Fixture loaded;
            try { loaded = Fixture.Load(path); }
            catch(FixtureException e) when(e.Message.StartsWith("header.json:", StringComparison.Ordinal)) {
                Console.Error.WriteLine($"Skipping {Path.GetFileName(Path.TrimEndingDirectorySeparator(path))}: {e.Message}");
                continue;
            }
            using var recording = loaded;
            bodies += recording.Bodies.Count;
            foreach(var actor in recording.Bodies) foreach(var (ask, seen) in errors) {
                var key = $"{recording.Header.StartedUtc} {actor.Gen} {actor.Entry.RigHash} {actor.Loaded} {ask}";
                write?.Write(key);
                if(read != null && read.ReadString() != key) throw new InvalidDataException("different recording, rig or request");
                Replay(actor, ask, seen, key, read, write);
            }
        }
        if(bodies == 0) throw new InvalidDataException("no readable bodies");
        // The largest step can be a toe or a finger, outside the joints saved frame by frame.
        foreach(var (ask, seen) in errors) {
            write?.Write(seen.Jump);
            write?.Write(seen.Where);
            seen.Report(ask, read?.ReadSingle(), read?.ReadString());
        }
        if(read != null && read.BaseStream.Position != read.BaseStream.Length) throw new InvalidDataException("unused reference frames");
        if(!before) {
            AtSurface(false);
            AtSurface(true);
            RiseAtWall();
            TapHeel(false);
            TapHeel(true);
        }
        return failed == 0 ? 0 : 1;
    }

    private sealed class JointChanges {
        internal readonly List<float> All = [], Held = [];
        internal Vector3 Now, Was;
        internal string Mean => $"new {Now / Held.Count:F0} old {Was / Held.Count:F0}";
    }

    private sealed class Differences {
        internal readonly JointChanges Hips = new(), Knees = new();
        internal readonly List<string> Apart = [];
        internal float Slip, Jump;
        internal string Slipped = "", Where = "";

        private static string Range(List<float> mm) {
            mm.Sort();
            return $"{(mm[(mm.Count - 1) / 2] + mm[mm.Count / 2]) / 2:F2} / {mm[^1]:F2}";
        }

        internal void Report(Request ask, float? oldJump, string? oldWhere) {
            var pin = $"{Slip:F2} mm {Slipped}";
            var step = $"{Jump:F2} mm {Where}";
            Console.WriteLine($"{ask}, foot slip {pin}");
            var steps = oldJump == null ? $"old {step}" : $"new {step}, old {oldJump:F2} mm {oldWhere}";
            Console.WriteLine($"    largest step beyond the animation, {steps}");
            if(oldJump == null) return;
            Console.WriteLine($"    all frames, median / worst mm, hips {Range(Hips.All)}, knees {Range(Knees.All)}");
            if(Hips.Held.Count > 0) {
                Console.WriteLine($"    settled ({Hips.Held.Count} frames), median / worst mm, hips {Range(Hips.Held)}, knees {Range(Knees.Held)}");
                Console.WriteLine($"    settled, mean mm from the animation (right, up, ahead), hips {Hips.Mean}, knees {Knees.Mean}");
            }
            foreach(var line in Apart) Console.WriteLine($"    {line}");
            Check($"{ask}, step beyond the animation", Jump <= 40, $"{step}, limit 40 mm");
            if(ask is Request.Caffeine or Request.Seated)
                Check($"{ask}, no larger step than before", Jump <= oldJump.Value, steps);
            Check($"{ask}, planted foot slip", Slip <= 1, $"{pin}, limit 1 mm");
        }
    }

    private static hkQsTransformf Recorded(FixtureTransform t) {
        var bone = Figure.Bone(t.T, t.R);
        (bone.Scale.X, bone.Scale.Y, bone.Scale.Z) = (t.S.X, t.S.Y, t.S.Z);
        return bone;
    }

    private static object Part(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on)!;

    // A planted foot keeps the incoming animation at the spot LeanStep put it, even when the actor turns.
    private static FixtureTransform? Planted(object? body, int side) {
        if(body == null) return FixtureTransform.Identity;
        var foot = ((Array)Part(body, "Feet")).GetValue(side)!;
        if(F(foot, "Done") < 1) return null;
        var at = Part(foot, "At");
        var basis = Part(body, "Base");
        var pivot = (Vector3)Part(basis, "Pivot");
        var step = (Vector2)Part(at, "Step");
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, F(at, "Yaw") * MathF.PI / 180);
        var shift = pivot - Vector3.Transform(pivot, turn) + new Vector3(step.X, 0, step.Y) * F(basis, "Unit");
        return new(shift, turn, Vector3.One);
    }

    // Model X points left. Keep the lengths in world millimetres, including the actor's scale.
    private static Vector3 FromAnimation(Vector3 change, Quaternion back) {
        var local = Vector3.Transform(change, back) * 1000;
        return local with { X = -local.X };
    }

    // The animation and the rig are recorded. The surface stays where the hand found it at the start.
    private static unsafe void Replay(FixtureBody actor, Request ask, Differences seen, string key, BinaryReader? read, BinaryWriter? write) {
        Start();
        _ = new Figure(Me, default);
        var skeleton = ((CharacterBase*)((GameObject*)Me.Address)->DrawObject)->Skeleton;
        var bones = actor.Bones.Take(actor.MainBones).ToArray();
        var pose = (hkaPose*)Figure.Make(bones.Select(b => (b.Name, b.Parent, Vector3.Zero, Quaternion.Identity)).ToArray()).Pose;
        skeleton->PartialSkeletonCount = 1;
        skeleton->PartialSkeletons[0].HavokPoses[0] = (ulong)pose;
        for(var j = 0; j < bones.Length; j++) pose->Skeleton->ReferencePose.Data[j] = Recorded(bones[j].Local!.Value);
        int Index(string name) => Array.FindIndex(bones, b => b.Name == name) is >= 0 and var i ? i : throw new InvalidDataException(name);
        var tracked = new[] { Index("n_hara"), Index("j_asi_b_l"), Index("j_asi_b_r") };
        var ankles = new[] { Index("j_asi_d_l"), Index("j_asi_d_r") };
        var toes = new[] { Index("j_asi_e_l"), Index("j_asi_e_r") };
        var slot = actor.SlotOf("in");
        var end = actor.Loaded - 1;
        if(end < 1) throw new InvalidDataException("no movement to compare");
        var start = actor.Record(0).Root(slot);
        var unit = bones[tracked[0]].Local!.Value.T.Y / .95f;
        Vector3 World(float x, float y, float z) => start.Apply(new Vector3(x, y, z) * unit);
        void Table(int side, float x) => Hand(side, World(x, .86f, .95f), Vector3.UnitY, World(x, .92f, .88f));
        if(ask is Request.Wall or Request.Kneel)
            Hand(0, World(.2f, 1.4f, .85f), Vector3.Transform(-Vector3.UnitZ, start.R), World(.2f, 1.34f, .80f));
        else if(ask is Request.Table or Request.BothHands or Request.TurnBack or Request.FootByHand or Request.SwayAtTable) Table(0, .2f);
        if(ask == Request.BothHands) Table(1, -.2f);
        if(ask is Request.Sway or Request.SwayAtTable) In(Me, .9f, walks: false);
        if(ask is Request.Caffeine or Request.Seated) In(Me, 0, wired: .9f);
        Sit(ask == Request.Seated);

        var last = new Vector3[bones.Length];
        var idle = new Vector3[bones.Length];
        var old = new Vector3[tracked.Length];
        var worst = new (float Distance, string Detail)[tracked.Length];
        var held = seen.Hips.Held.Count;
        var leans = ask is Request.Sway or Request.Caffeine or Request.Seated ? null :
            (System.Collections.IDictionary)h.Get("standing.leanBodies|leanBodies")!;
        var moved = false;
        // A short take runs backwards and forwards to give the approach and the return time at 60 fps.
        var frames = Math.Max(actor.Loaded, 240);
        for(var tick = 0; tick < frames; tick++) {
            var record = actor.Record(end - Math.Abs(end - tick % (2 * end)));
            if(!record.Has("in") || !record.InSync("in")) throw new InvalidDataException($"unreadable pose at {record.Frame}");
            write?.Write(record.Frame);
            if(read != null && read.ReadInt32() != record.Frame) throw new InvalidDataException("different frames");
            var root = record.Root(slot);
            if(ask == Request.TurnBack) {
                var yaw = Math.Max(0, 30 - Math.Abs(tick - 40)) * MathF.PI / 180;
                root = root with { R = root.R * Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) };
            }
            skeleton->Transform.Position = root.T;
            skeleton->Transform.Rotation = root.R;
            skeleton->Transform.Scale = root.S;
            for(var j = 0; j < bones.Length; j++) pose->ModelPose.Data[j] = Recorded(record.Bone(slot, j));
            var level = Math.Clamp((85 - Math.Abs(tick - 125)) / 40f, 0, 1.2f);
            if(ask == Request.Kneel) Level(level);
            if(ask == Request.FootByHand && tick == 100)
                h["legPoses"] = new[] { New("LegPose", ("Foot", new Vector3(.1f, .04f, -.16f)), ("Yaw", 20f), ("Pitch", 10f), ("Knee", .3f)), New("LegPose") };
            Step(null);
            After();
            for(var j = 0; j < bones.Length; j++) {
                var t = pose->ModelPose[j].Translation;
                var at = root.Apply(new(t.X, t.Y, t.Z));
                var animated = root.Apply(record.Bone(slot, j).T);
                var name = bones[j].Name;
                if(!float.IsFinite(at.LengthSquared() + animated.LengthSquared())) throw new InvalidDataException($"{ask} frame {record.Frame}, {name}");
                var distance = 1000 * Vector3.Distance(at, animated);
                moved |= distance > 1;
                var extra = tick == 0 ? distance : 1000 * (Vector3.Distance(at, last[j]) - Vector3.Distance(animated, idle[j]));
                if(extra > seen.Jump) {
                    seen.Jump = extra;
                    seen.Where = $"{name}, frame {record.Frame}, tick {tick} ({key})";
                }
                (last[j], idle[j]) = (at, animated);
            }
            var body = leans == null ? null : leans[Me.Address] ?? throw new InvalidDataException($"no surface stance at tick {tick} ({key})");
            var transfer = body == null ? 0 : F(Part(body, "Bend"), "Kneel");
            if(transfer <= .5f) for(var side = 0; side < 2; side++) {
                if(ask == Request.FootByHand && side == 0 && tick >= 100) continue;  // held up by hand
                if(Planted(body, side) is not { } plant) continue;
                void Pin(int index) {
                    var target = root.Apply(plant.Apply(record.Bone(slot, index).T));
                    var slip = 1000 * Vector3.Distance(last[index], target);
                    if(slip <= seen.Slip) return;
                    seen.Slip = slip;
                    seen.Slipped = $"{bones[index].Name}, frame {record.Frame}, tick {tick} ({key})";
                }
                // Caffeine taps a heel about the ball of the foot.
                if(ask is not (Request.Caffeine or Request.Seated)) Pin(ankles[side]);
                Pin(toes[side]);
            }
            // Both builds must have finished stepping. The kneel is held in the middle, before the return.
            var settled = ask == Request.Kneel ? level == 1.2f && transfer >= .99f : tick >= frames * 2 / 3;
            if(settled && body != null) settled = (bool)h.Call("standing.Arrived|LeanArrived", Me.Address)!;
            var centre = (last[ankles[0]] + last[ankles[1]]) * .5f;
            if(write != null) {
                write.Write(settled);
                foreach(var index in tracked) { var at = last[index]; write.Write(at.X); write.Write(at.Y); write.Write(at.Z); }
                write.Write(centre.X); write.Write(centre.Y); write.Write(centre.Z);
                continue;
            }
            settled = read!.ReadBoolean() && settled;
            for(var i = 0; i < old.Length; i++) old[i] = new(read.ReadSingle(), read.ReadSingle(), read.ReadSingle());
            var oldCentre = new Vector3(read.ReadSingle(), read.ReadSingle(), read.ReadSingle());
            var back = Quaternion.Inverse(root.R);
            for(var i = 0; i < tracked.Length; i++) {
                var index = tracked[i];
                var change = i == 0 ? seen.Hips : seen.Knees;
                var distance = 1000 * Vector3.Distance(last[index], old[i]);
                change.All.Add(distance);
                if(!settled) continue;
                change.Held.Add(distance);
                change.Now += FromAnimation(last[index] - idle[index], back);
                change.Was += FromAnimation(old[i] - idle[index], back);
                if(distance <= 50 || distance <= worst[i].Distance) continue;
                var feet = FromAnimation(centre - oldCentre, back);
                var hips = FromAnimation(last[tracked[0]] - old[0], back);
                var knee = i == 0 ? "" : $", knee relative to hips {FromAnimation(last[index] - old[i], back) - hips:F0}";
                worst[i] = (distance, $"{bones[index].Name} {distance:F1} mm at frame {record.Frame}, tick {tick} ({key}), change in mm at ankle midpoint {feet:F0}, hips relative to it {hips - feet:F0}{knee}");
            }
        }
        if(!moved) throw new InvalidDataException($"{key} left the animation untouched");
        if(read != null && held == seen.Hips.Held.Count) seen.Apart.Add($"no shared settled frames ({key})");
        foreach(var peak in worst) if(peak.Distance > 50) seen.Apart.Add($"settled over 50 mm, {peak.Detail}");
    }

    // Straighten the tapping leg. Even the last fraction of the heel's turn moves the knee.
    private static unsafe void TapHeel(bool seated) {
        Start();
        var one = new Figure(Me, Here, 1.2f, whole: true);
        In(Me, 0, wired: .9f);
        Sit(seated);
        var knee = Enumerable.Range(0, one.Pose->Skeleton->Bones.Length).Single(i => one.Pose->Skeleton->Bones[i].Name.String == "j_asi_b_l");
        var toe = one.At("j_asi_e_l");
        var ankle = one.At("j_asi_d_l").Y;
        var last = one.At("j_asi_b_l");
        last.Z = (one.At("j_asi_a_l").Z + one.At("j_asi_d_l").Z) * .5f;
        var straight = last.Z - Here.Z;
        float jump = 0, slip = 0, lift = 0;
        for(var i = 0; i < 240; i++) {
            one.Stand();
            one.Pose->ModelPose.Data[knee].Translation.Z = straight;
            Step(null);
            After();
            var at = one.At("j_asi_b_l");
            jump = MathF.Max(jump, Vector3.Distance(last, at));
            last = at;
            slip = MathF.Max(slip, Vector3.Distance(toe, one.At("j_asi_e_l")));
            lift = MathF.Max(lift, one.At("j_asi_d_l").Y - ankle);
        }
        var how = seated ? "seated" : "standing";
        Check($"heel taps over a planted toe, {how}", lift > .04f && slip <= .001f, $"lift {lift * 1000:F2} mm, slip {slip * 1000:F2} mm");
        Check($"no knee jump with a tapping heel, {how}", jump <= .04f, $"{jump * 1000:F2} mm");
    }

    // Hold the animation still. Compare the shoulder with the preview once the last step has settled.
    private static void AtSurface(bool wall, bool swayAfter = true, bool both = false) {
        Start();
        var one = new Figure(Me, Here, whole: true);
        Step(one);
        h.Call("standing.LeanRead", Me.Address);
        if(both) OnTable(1);
        var wrist = Here + (wall ? new Vector3(.2f, 1.34f, .8f) : new Vector3(.2f, .92f, .88f));
        var now = (Shoulder: one.At("j_ude_a_l"), Quaternion.Identity, 1f, 1f);
        var spot = Here + (wall ? new Vector3(.2f, 1.4f, .85f) : new Vector3(.2f, .86f, .95f));
        var plan = New("LeanHand", ("At", spot), ("Out", wall ? -Vector3.UnitZ : Vector3.UnitY), ("Wrist", wrist), ("Keep", .30f));
        var preview = ((Vector3 Shoulder, Quaternion Frame, float Scale, float Outward))h.Call("standing.ArmPlanned", Me.Address, 0, now, plan, false)!;
        ((System.Collections.IDictionary)h.Get("leans.resting|leans")!)[Key(0)] = plan;
        for(var i = 0; i < 240; i++) Step(one);
        var error = 1000 * Vector3.Distance(preview.Shoulder, one.At("j_ude_a_l"));
        var facing = Vector3.Distance(Vector3.Transform(Vector3.UnitZ, preview.Frame), one.Faces("j_sebo_c"));
        var place = wall ? "wall" : both ? "table with both hands" : "table";
        var shortBy = F(plan, "Short");
        Check($"shoulder as previewed at a {place}", shortBy <= .03f && error <= 1 && facing <= .002f && Vector3.Distance(preview.Shoulder, now.Shoulder) > .1f,
            $"{error:F2} mm, facing off by {facing}, {shortBy * 1000:F2} mm short");

        if(!swayAfter) return;
        var pins = new[] { "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r" }.Select(b => (Bone: b, At: one.At(b))).ToArray();
        var hips = one.At("n_hara");
        float sway = 0, slip = 0;
        In(Me, .9f, walks: false);
        for(var i = 0; i < 180; i++) {
            // A small turn and straight back, below the angle for taking another step.
            one.Go(Here, Math.Max(0, 15 - Math.Abs(i - 90)));
            Step(one);
            sway = MathF.Max(sway, Vector3.Distance(hips, one.At("n_hara")));
            foreach(var pin in pins) slip = MathF.Max(slip, Vector3.Distance(pin.At, one.At(pin.Bone)));
        }
        Check($"sway and turn with both feet planted at a {place}", sway > .005f && slip <= .001f, $"sway {sway * 1000:F2} mm, slip {slip * 1000:F2} mm");
    }

    // The trailing leg is nearly straight just as the first foot lands. A still animation
    // leaves the whole step of each joint to the approach and the transfer onto the knees.
    private static void StrideAndKneel() {
        Start();
        const float size = 1.2f;
        var one = new Figure(Me, Here, size, whole: true);
        Hand(0, Here + new Vector3(.14f, 1.4f, .85f) * size, -Vector3.UnitZ, Here + new Vector3(.14f, 1.34f, .80f) * size);
        string[] bones = ["n_hara", "j_asi_b_l", "j_asi_b_r", "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r"];
        var last = bones.Select(one.At).ToArray();
        var firstStep = last[3].Z + .33f * size;
        var upright = last[0].Y;
        var worst = (Step: 0f, Bone: "", Tick: 0);
        for(var tick = 0; tick < 480; tick++) {
            if(tick == 100) LetGo();
            Level(Math.Clamp((120 - Math.Abs(tick - 220)) / 40f, 0, 1.2f));
            Step(one);
            for(var j = 0; j < bones.Length; j++) {
                var at = one.At(bones[j]);
                var step = Vector3.Distance(last[j], at);
                if(step > worst.Step) worst = (step, bones[j], tick);
                last[j] = at;
            }
            if(tick == 22) Check("first foot down in .36 seconds", MathF.Abs(MathF.Max(last[3].Z, last[4].Z) - firstStep) < .001f);
            if(tick == 99) Check("both feet past the first step", MathF.Min(last[3].Z, last[4].Z) > firstStep);
            if(tick == 220) Check("both knees down after the approach", last[1..3].All(knee => MathF.Abs(knee.Y - Here.Y - .055f * size) < .001f));
        }
        Check("upright again after kneeling", MathF.Abs(last[0].Y - upright) < .001f);
        Check("no jump through the stride, kneel and return", worst.Step <= .04f, $"{worst.Bone} {worst.Step * 1000:F2} mm at tick {worst.Tick}");
    }

    // Down by the wheel, a hand put on a table, let go of again, and the wheel back up. The idle has the hips tilted.
    private static void HandOnWhileDown() {
        string[] watch = ["n_hara", "j_sebo_c", "j_kao", "j_asi_b_l", "j_asi_b_r", "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r"];
        foreach(var uneven in new[] { 0f, .015f })
            foreach(var down in new[] { .5f, 1f, 1.2f, 1.4f, 2.26f }) {
                Start();
                var one = new Figure(Me, Here, 1.04f) { Uneven = uneven };
                void Frame() { Step(one); h.Call("crouchFrame.AfterKisses"); h.Call("stances.KissStancesHold"); After(); }
                // (risen on the knees: there by way of them)
                foreach(var level in new[] { MathF.Min(down, 1.2f), down }) {
                    h["crouching.yours"] = level;
                    for(var tick = 0; tick < 160; tick++) Frame();
                }
                var standing = Here.Y + .95f * 1.04f;
                var last = watch.Select(one.At).ToArray();
                var facing = one.TurnOf("n_hara");
                foreach(var part in new[] { "a hand put on something", "let go of", "the wheel up" }) {
                    if(part == "a hand put on something") { OnTable(); h.Call("standing.FromCrouch|LeanFromCrouch"); }
                    if(part == "let go of") LetGo();
                    var (step, where, turn) = (0f, "", 0f);
                    for(var tick = 0; tick < 300; tick++) {
                        if(part == "the wheel up" && tick % 4 == 0) h.Call("standing.Wheel", Me.Address, 1f);
                        Frame();
                        for(var i = 0; i < watch.Length; i++) {
                            var now = one.At(watch[i]);
                            var by = Vector3.Distance(last[i], now);
                            if(by > step || !float.IsFinite(by)) (step, where) = (by, $"{watch[i]} at tick {tick}");
                            last[i] = now;
                        }
                        turn = MathF.Max(turn, 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(facing, one.TurnOf("n_hara"))))) * 180 / MathF.PI);
                        facing = one.TurnOf("n_hara");
                    }
                    var up = last[0].Y - standing;
                    var ends = part == "the wheel up" ? MathF.Abs(up) < .06f : up < -.05f;
                    Check($"down to {N(down)}, hips uneven by {uneven * 1000:F0} mm: {part}", step <= .04f && turn <= 2 && ends,
                        $"{step * 1000:F1} mm at most, {where}, turned {turn:F2} degrees at most, hips {up * 1000:F0} mm from standing");
                }
            }
    }

    // As the knees come up the wall allows another step forward.
    private static void RiseAtWall() {
        Start();
        const float size = 1.2f;
        var one = new Figure(Me, Here, size, whole: true);
        Hand(0, Here + new Vector3(.1f, 1.4f, .85f) * size, -Vector3.UnitZ, Here + new Vector3(.1f, 1.34f, .80f) * size);
        for(var tick = 0; tick < 232; tick++) {
            Level(Math.Clamp((tick - 40) / 40f, 0, 1.2f));
            Step(one);
        }
        string[] knees = ["j_asi_b_l", "j_asi_b_r"];
        var last = knees.Select(one.At).ToArray();
        Check("kneeling at the wall", last.All(knee => MathF.Abs(knee.Y - Here.Y - .055f * size) < .001f));
        var worst = (Step: 0f, Bone: "", Tick: 0);
        for(var tick = 0; tick < 128; tick++) {
            Level(MathF.Max(0, (48 - tick) / 40f));
            Step(one);
            for(var j = 0; j < knees.Length; j++) {
                var at = one.At(knees[j]);
                var step = Vector3.Distance(last[j], at);
                if(step > worst.Step) worst = (step, knees[j], tick);
                last[j] = at;
            }
        }
        Check("up again with the hand still on the wall", last.All(knee => knee.Y - Here.Y > .4f * size));
        Check("no jump rising at the wall", worst.Step <= .04f, $"{worst.Bone} {worst.Step * 1000:F2} mm at tick {worst.Tick}");
    }

    private static void KneesBack() {
        Start();
        var one = new Figure(Me, Here, whole: true);
        OnWall();
        Level(1);
        for(var i = 0; i < 180; i++) Step(one);
        LetGo();
        for(var i = 0; i < 90; i++) Step(one);
        string[] bones = ["n_hara", "j_asi_b_l", "j_asi_b_r", "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r"];
        var start = bones.Select(one.At).ToArray();
        var last = start.ToArray();
        float slip = 0, jump = 0;
        void Hold(float level, int frames, bool planted) {
            Level(level);
            for(var i = 0; i < frames; i++) {
                Step(one);
                for(var j = 0; j < bones.Length; j++) {
                    var at = one.At(bones[j]);
                    jump = MathF.Max(jump, Vector3.Distance(last[j], at));
                    if(planted && j >= 3) slip = MathF.Max(slip, Vector3.Distance(start[j], at));
                    last[j] = at;
                }
            }
        }
        Hold(1.2f, 14, true);
        Hold(1, 60, true);
        Hold(1.2f, 120, false);
        Check("both knees on the floor", last[1..3].All(knee => MathF.Abs(knee.Y - Here.Y - .055f) < .001f));
        Hold(1, 100, false);
        Hold(1, 1, true);
        Check("turn back before lifting the feet, and return to the same pins from both knees", slip <= .001f, $"{slip * 1000:F2} mm");
        Check("no jump onto the knees or off them", jump <= .04f, $"{jump * 1000:F2} mm");

        // All the way apart is more than these legs can span at the lowest allowed height.
        Level(0);
        var left = New("LegPose", ("Foot", new Vector3(.62f, 0, 0)));
        h["legPoses"] = new[] { left, New("LegPose", ("Foot", new Vector3(-.62f, 0, 0))) };
        for(var i = 0; i < 180; i++) Step(one);
        var drop = Here.Y + .95f - one.At("n_hara").Y;
        var width = Vector3.Distance(one.At("j_asi_d_l"), one.At("j_asi_d_r"));
        Check("feet placed by hand lower the hips at most .22", MathF.Abs(drop - .22f) < .001f && width > 1.2f, $"drop {drop}, width {width}");

        var handle = h.Call("standing.LegForHandle", Me.Address, 0)!;
        var stood = (Vector3)Part(handle, "Stood");
        var eye = one.At("j_asi_d_l") + Vector3.UnitY;
        h.Call("FootFrom", handle, eye, -Vector3.UnitY, true);
        var back = (Vector3)h.Call("FootFor", handle, left, eye, Vector3.Normalize(stood - eye))!;
        Check("dragging an outstretched foot back to its step clears the offset", back.Length() < .001f, N(back));
    }

    private static void LegHandles(float pitch, float lever) {
        Start();
        const float size = 1.04f, degree = MathF.PI / 180;
        var one = new Figure(Me, Here, size, whole: true);
        OnWall();
        Level(.4f);
        for(var i = 0; i < 180; i++) Step(one);
        LetGo();
        for(var i = 0; i < 90; i++) Step(one);
        var bones = new[] { "j_asi_b_l", "j_asi_b_r", "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r" };
        var last = bones.Select(one.At).ToArray();
        var jump = 0f;
        void Mirror(float swing) {
            var left = New("LegPose", ("Foot", new Vector3(.1f, .04f, 0)), ("Yaw", 80f), ("Pitch", pitch), ("Knee", swing));
            h["legPoses"] = new[] { left, left.GetType().GetProperty("Mirrored", Headless.Any)!.GetValue(left)! };
            for(var i = 0; i < 90; i++) {
                Step(one);
                for(var j = 0; j < last.Length; j++) {
                    var at = one.At(bones[j]);
                    jump = MathF.Max(jump, Vector3.Distance(last[j], at));
                    last[j] = at;
                }
            }
        }
        Mirror(0);
        var before = last.ToArray();
        Mirror(.3f);
        Check($"no jump when a mirrored drag arrives at once, pitch {pitch}", jump <= .04f, $"{jump * 1000:F2} mm");
        for(var side = 0; side < 2; side++) {
            var handle = h.Call("standing.LegForHandle", Me.Address, side)!;
            var joints = Headless.Field(handle.GetType(), "Joints")!.GetValue(handle)!;
            Vector3 Point(string name) => (Vector3)Headless.Field(handle.GetType(), name)!.GetValue(handle)!;
            var sign = side == 0 ? 1 : -1;
            var hip = Point("Hip");
            var ankle = Point("Ankle");
            var facing = (Quaternion)Headless.Field(handle.GetType(), "Facing")!.GetValue(handle)!;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, sign * 80 * degree) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * degree);
            var toe = ankle + Vector3.Transform(new Vector3(sign * .005f, -.055f, .115f) * size, facing * turn);
            var pin = Point("Stood") + Vector3.Transform(new Vector3(sign * .1f, .04f + lever * MathF.Sin(MathF.Abs(pitch) * degree), 0) * size, facing);
            var knee = hip + Vector3.Transform(before[side] - hip, Quaternion.CreateFromAxisAngle(Vector3.Normalize(ankle - hip), sign * .3f));
            Check($"foot {side} turns and rises with its handle, pitch {pitch}", Vector3.Distance(ankle, pin) < .001f && Vector3.Distance(ankle, last[side + 2]) < .001f &&
                Vector3.Distance(toe, last[side + 4]) < .001f && Vector3.Distance(toe, Point("Toe")) < .001f);
            Check($"knee {side} swings about the planted leg, pitch {pitch}", F(joints, "Swing") == .3f && Vector3.Distance(ankle, before[side + 2]) < .001f &&
                Vector3.Distance(knee, last[side]) < .001f && Vector3.Distance(knee, Point("Knee")) < .001f);
        }
    }
}
