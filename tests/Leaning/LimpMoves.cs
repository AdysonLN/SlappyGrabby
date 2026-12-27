using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Ape;
using Ape.Posing;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy.Tests;

// What hangs limp (source/Dangle.cs, source/CarryPoser.cs) and bodies put in a whole pose (carried, knocked down in source/FightPose.cs, passed out in
// source/RpPassOut.cs). The steps as they were before APE had them are kept here, and today's held against them; Limps() is for two builds (Frames.cs).
internal static unsafe partial class Program {
    // ---------------------------------------------------------------- the steps as they were

    private struct OldLimp { public Vector3 At, Speed, Was, WorldWas, WorldSpeed, Shove, Goal; public bool On; }
    private sealed record Loose(float Damp, float Most, float Slump);
    private sealed record Way(float Gravity, float Damp, float Stiff, float Slump, float Shove, float MaxSpeed);

    private static Vector3 OldLong(ref OldLimp part, Loose spec, Vector3 pivot, Vector3 posedEnd, float length, Vector3 forward, float strength, float dt, Way style) {
        if(!part.On || Vector3.Distance(part.At, pivot) > length * 2.5f + 0.3f || Vector3.Distance(part.Was, pivot) > 1f || !float.IsFinite(part.At.X) || !float.IsFinite(part.Speed.X)) {
            part = new OldLimp { At = posedEnd, Was = pivot, On = true };
            return posedEnd;
        }
        var pivotSpeed = (pivot - part.Was) / dt;
        part.Was = pivot;
        var damp = (spec.Damp + 22f * (1f - MathF.Min(strength, 1f))) / MathF.Max(strength, 1f) * style.Damp;
        if(spec.Slump > 0f) damp = MathF.Max(damp, 2f * MathF.Sqrt(spec.Slump * style.Slump));
        var gravity = new Vector3(0, -9.8f * style.Gravity, 0);
        var slumped = Vector3.Zero;
        if(spec.Slump > 0f) {
            var side = Vector3.Cross(Vector3.UnitY, forward);
            var up = posedEnd - pivot;
            slumped = side.LengthSquared() > 1e-6f && up.LengthSquared() > 1e-8f
                ? pivot + Vector3.Transform(up, Quaternion.CreateFromAxisAngle(Vector3.Normalize(side), spec.Most * 0.8f * MathF.PI / 180)) : posedEnd;
        }
        var h = dt / 3;
        for(var n = 0; n < 3; n++) {
            var pull = (spec.Slump > 0f ? (slumped - part.At) * spec.Slump * style.Slump : gravity) - (part.Speed - pivotSpeed) * damp;
            part.Speed += pull * h;
            var was = part.At;
            part.At += part.Speed * h;
            var arm = part.At - pivot;
            var far = arm.Length();
            if(far > 1e-4f) part.At = pivot + arm / far * length;
            part.Speed = (part.At - was) / h;
            var fast = part.Speed.Length();
            if(style.MaxSpeed != 3f && fast > style.MaxSpeed * 4f) part.Speed *= style.MaxSpeed * 4f / fast;
        }
        return part.At;
    }

    private static Vector3 OldShort(ref OldLimp part, Vector3 pivotWorld, Vector3 posedWorld, float length, Vector3 rootAt, Quaternion rootTurn, float strength, float dt, Way style, bool held, float slump) {
        var toBody = Quaternion.Inverse(rootTurn);
        var pivot = Vector3.Transform(pivotWorld - rootAt, toBody);
        var posed = Vector3.Transform(posedWorld - rootAt, toBody);
        if(slump > 0f) posed = pivot + Vector3.Transform(posed - pivot, Quaternion.CreateFromAxisAngle(Vector3.UnitX, slump * style.Slump));
        if(!part.On || Vector3.Distance(part.Was, pivot) > 0.25f || Vector3.Distance(part.WorldWas, pivotWorld) > 1f ||
           !float.IsFinite(part.At.X) || !float.IsFinite(part.Speed.X) || !float.IsFinite(part.Shove.X)) {
            part = new OldLimp { At = posed, Was = pivot, WorldWas = pivotWorld, On = true };
            return posedWorld;
        }
        var worldSpeed = (pivotWorld - part.WorldWas) / dt;
        var jolt = (worldSpeed - part.WorldSpeed) / dt;
        part.WorldWas = pivotWorld;
        part.WorldSpeed = worldSpeed;
        part.Shove = Vector3.Lerp(part.Shove, jolt, 1f - MathF.Exp(-dt * 15f));
        var shove = part.Shove.Length() > 25f ? part.Shove * (25f / part.Shove.Length()) : part.Shove;
        part.At += pivot - part.Was;
        part.Was = pivot;
        if(held) {
            part.Speed = part.Shove = Vector3.Zero;
            var heldArm = part.At - pivot;
            if(heldArm.LengthSquared() > 1e-10f) part.At = pivot + Vector3.Normalize(heldArm) * length;
            return rootAt + Vector3.Transform(part.At, rootTurn);
        }
        var gravity = Vector3.Transform(new Vector3(0, -9.8f * style.Gravity * (slump > 0f ? 0.35f : 1f), 0), toBody);
        var push = gravity - Vector3.Transform(shove, toBody) * 0.6f * MathF.Max(strength, 1f) * style.Shove;
        var stiff = (strength <= 1f ? 30f + (1f - strength) * 300f : 30f / (strength * strength)) * style.Stiff;
        var damp = 2f * MathF.Sqrt(stiff) * 0.6f * MathF.Sqrt(style.Damp);
        var h = dt / 4;
        for(var n = 0; n < 4; n++) {
            part.Speed += (push + (posed - part.At) * stiff - part.Speed * damp) * h;
            var was = part.At;
            part.At += part.Speed * h;
            var arm = part.At - pivot;
            var far = arm.Length();
            if(far > 1e-5f) part.At = pivot + arm / far * length;
            part.Speed = (part.At - was) / h;
            var fast = part.Speed.Length();
            if(fast > style.MaxSpeed) part.Speed *= style.MaxSpeed / fast;
        }
        return rootAt + Vector3.Transform(part.At, rootTurn);
    }

    private static Vector3 OldCarried(ref OldLimp part, float stiff, float damp, float fall, bool kept, Vector3 pivot, Vector3 goal, float length, float dt, (Vector3, Vector3, float)[] bodies, float floor) {
        if(!part.On || Vector3.Distance(part.At, goal) > length * 2.5f + 0.3f || !float.IsFinite(part.At.X) || !float.IsFinite(part.Speed.X)) {
            part = new OldLimp { At = goal, Goal = goal, On = true };
            return goal;
        }
        var goalSpeed = (goal - part.Goal) / dt;
        if(goalSpeed.Length() > 25f) goalSpeed = Vector3.Zero;
        part.Goal = goal;
        var h = dt / 2;
        for(var n = 0; n < 2; n++) {
            var pull = (goal - part.At) * stiff - (part.Speed - goalSpeed) * damp;
            pull.Y -= fall;
            part.Speed += pull * h;
            part.At += part.Speed * h;
            if(kept) {
                foreach(var (from, to, wide) in bodies) {
                    var along = to - from;
                    var u = along.LengthSquared() > 1e-8f ? Math.Clamp(Vector3.Dot(part.At - from, along) / along.LengthSquared(), 0f, 1f) : 0f;
                    var off = part.At - (from + along * u);
                    var gap = off.Length();
                    if(gap < wide && gap > 1e-5f) {
                        var outward = off / gap;
                        part.At += outward * (wide - gap);
                        var into = Vector3.Dot(part.Speed, outward);
                        if(into < 0) part.Speed -= outward * into;
                    }
                }
                if(part.At.Y < floor) { part.At.Y = floor; if(part.Speed.Y < 0) part.Speed.Y = 0; }
            }
            var arm = part.At - pivot;
            var far = arm.Length();
            if(far > 1e-4f) part.At = pivot + arm / far * length;
        }
        return part.At;
    }

    // ---------------------------------------------------------------- today's against them

    private static float Number(object of, string field) => (float)of.GetType().GetProperty(field, Headless.Any)!.GetValue(of)!;

    /// <summary>Where somebody walking, running, stopping short and put elsewhere is by then, and which way they face.</summary>
    private static (Vector3 At, float Yaw) Walked(float time, bool jumps = true) {
        var along = time < .5f ? 0 : time < 1.5f ? 2 * (time - .5f) : time < 2.2f ? 2 + 6 * (time - 1.5f) : 6.2f;
        return (new Vector3(0, .02f * MathF.Sin(time * 14), along) + (jumps && time > 2.8f ? new Vector3(5, 0, -3) : default), 25 * MathF.Sin(time * 1.3f));
    }

    private static void LimpSteps() {
        const BindingFlags any = Headless.Any;
        Type loose = Headless.Kind("Dangles")!, carried = Headless.Kind("CarryPoser")!;
        MethodInfo longStep = loose.GetMethod("LimpStep", any)!, shortStep = loose.GetMethod("LimpStepShort", any)!, carryStep = carried.GetMethod("DangleStep", any)!;
        var specs = ((Array)loose.GetField("LooseSpecs", any)!.GetValue(null)!).Cast<object>().ToArray();
        var styles = ((Array)loose.GetField("LooseStyles", any)!.GetValue(null)!).Cast<object>().ToArray();
        var hung = ((Array)carried.GetField("CarryDangles", any)!.GetValue(null)!).Cast<Array>().SelectMany(a => a.Cast<object>()).Distinct().ToArray();
        var random = new Random(8);
        float R(float a, float b) => a + (b - a) * random.NextSingle();
        Vector3 Any(float r) => new(R(-r, r), R(-r, r), R(-r, r));
        foreach(var fps in new[] { 30, 60, 144 }) {
            float[] far = new float[3];
            var frames = 0;
            var dt = 1f / fps;
            for(var n = 0; n < 420; n++) {
                object spec = specs[n % specs.Length], style = styles[n % styles.Length], hang = hung[n % hung.Length];
                var way = new Way(Number(style, "Gravity"), Number(style, "Damp"), Number(style, "Stiff"), Number(style, "Slump"), Number(style, "Shove"), Number(style, "MaxSpeed"));
                var its = new Loose(Number(spec, "Damp"), Number(spec, "Most"), Number(spec, "Slump"));
                float strength = R(0, 2), length = R(.03f, .5f), slump = n % 2 == 0 ? R(.1f, .5f) : 0;
                Vector3 hangsAt = new(R(-.3f, .3f), R(.7f, 1.5f), R(-.1f, .1f)), way0 = Vector3.Normalize(Any(1)), way1 = Vector3.Normalize(Any(1)), wobble = Any(.05f);
                OldLimp a = default, b = default, c = default;
                object today = new LimpState(), todayShort = new LimpState(), todayCarried = new LimpState();
                var run = Activator.CreateInstance(carried.GetNestedType("DangleRun", any)!, true)!;
                for(var f = 0; f < 4 * fps; f++, frames++) {
                    var time = f * dt;
                    var (root, yaw) = Walked(time);
                    var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180);
                    var pivot = root + Vector3.Transform(hangsAt + wobble * MathF.Sin(time * 5), turn);
                    var end = pivot + Vector3.Transform(Vector3.Normalize(Vector3.Lerp(way0, way1, .5f + .4f * MathF.Sin(time * 3))), turn) * length;
                    var held = time is > 1.7f and < 1.9f;
                    var forward = Vector3.Transform(Vector3.UnitZ, turn);

                    object?[] args = [today, spec, pivot, end, forward, strength, dt, style];
                    var now = (Vector3)longStep.Invoke(null, args)!;
                    far[0] = MathF.Max(far[0], Vector3.Distance(now, OldLong(ref a, its, pivot, end, length, forward, strength, dt, way)));
                    today = Same(args[0]!, a);

                    args = [todayShort, pivot, end, root, turn, strength, dt, style, held, slump];
                    now = (Vector3)shortStep.Invoke(null, args)!;
                    var on = b.On;
                    var before = OldShort(ref b, pivot, end, length, root, turn, strength, dt, way, held, slump);
                    // (starting: one that slumps is there at once. It was drawn as animated for that one frame, and there in the next)
                    if(on && !(b.Speed == default && !held)) far[1] = MathF.Max(far[1], Vector3.Distance(now, before));
                    todayShort = Same(args[0]!, b);

                    (Vector3, Vector3, float)[] bodies = [(root + new Vector3(0, 1, 0), root + new Vector3(0, 1.5f, 0), .165f), (root + new Vector3(0, 1, 0), root + new Vector3(0, .5f, 0), .165f)];
                    var into = (Sweep[])Headless.Field(run.GetType(), "Bodies")!.GetValue(run)!;
                    for(var i = 0; i < 2; i++) into[i] = new(bodies[i].Item1, bodies[i].Item2, bodies[i].Item3, bodies[i].Item3);
                    Headless.Set(run, "BodyCount", 2);
                    Headless.Set(run, "Floor", root.Y + .03f);
                    Headless.Set(run, "Dt", dt);
                    args = [todayCarried, hang, pivot, end, run];
                    now = (Vector3)carryStep.Invoke(null, args)!;
                    far[2] = MathF.Max(far[2], Vector3.Distance(now, OldCarried(ref c, Number(hang, "Stiff"), Number(hang, "Damp"), Number(hang, "Fall"),
                        (bool)hang.GetType().GetProperty("Kept", any)!.GetValue(hang)!, pivot, end, length, dt, bodies, root.Y + .03f)));
                    todayCarried = Same(args[0]!, c);
                }
            }
            Console.WriteLine($"     limp steps at {fps} fps, {frames} frames each: a long part {1000 * far[0]:0.0000} mm off the old step, a short one {1000 * far[1]:0.0000}, a carried one {1000 * far[2]:0.0000}");
            for(var i = 0; i < 3; i++) Check($"{new[] { "a long limp part", "a short limp part", "a carried one's limp part" }[i]} swings as before, {fps} fps", far[i] < 5e-5f, $"{1000 * far[i]} mm");
        }

        // (each frame from the same place: a loose one magnifies the last decimals till the two swing differently)
        static object Same(object today, in OldLimp old) => (LimpState)today with { End = old.At, Velocity = old.Speed };

        // (soft parts, a direction each: APE's step with a rod of length 1)
        float soft = 0;
        for(var n = 0; n < 600; n++) {
            float stiff = R(20, 400), damp = 2 * R(.1f, .5f) * MathF.Sqrt(stiff), most = n % 2 == 0 ? 25 : 30, step = n % 2 == 0 ? 1 / 90f : 1 / 60f;
            Vector3 d = Vector3.Normalize(Any(1)), spin = default, e = d, turns = default, from = Vector3.Normalize(Any(1)), to = Vector3.Normalize(Any(1)), push = Any(40);
            for(var f = 0; f < 300; f++) {
                var want = Vector3.Normalize(Vector3.Lerp(from, to, .5f + .4f * MathF.Sin(f * .05f)));
                var shove = push * MathF.Sin(f * .11f);
                spin += ((want - d) * stiff - spin * damp + (shove - d * Vector3.Dot(shove, d))) * step;
                if(spin.Length() > most) spin = Vector3.Normalize(spin) * most;
                d = Vector3.Normalize(d + spin * step);
                LimpLimb.Step(ref e, ref turns, default, 1, want, new(stiff, damp, shove - e * Vector3.Dot(shove, e), 1, most, KeepAlong: true), step);
                soft = MathF.Max(soft, Vector3.Distance(d, e));
            }
        }
        Console.WriteLine($"     a soft part's direction {soft:0.000000} off the old step");
        Check("a soft part swings as before", soft < 1e-3f, $"{soft}");
    }

    /// <summary>Knocked down: once they lie there each bone is turned from its rest, against its parent, as the floor pose has it, at the body's own lengths.</summary>
    private static void KnockedDown() {
        var data = Headless.Kind("FightData")!;
        object? Of(string field) => data.GetField(field, Headless.Any)!.GetValue(null);
        var names = (string[])Of("Bones")!;
        var hips = (Vector3[])Of("DeathHips")!;
        var poses = (Quaternion[][])Of("Deaths")!;
        float turned = 0, lengths = 0, placed = 0;
        for(var n = 0; n < 2 * poses.Length; n++) {
            var mirror = n % 2 == 1;
            var size = new[] { .6f, 1, 1.4f }[n % 3];
            var two = new Two(size);
            var side = Headless.New("FightRules+FightSide", ("DownPose", n / 2), ("DownMirror", mirror), ("DownAt", 100.0), ("Down", true));
            two.Go(1, _ => h.Call("fight.PoseFighter", Me.Address, side, 130.0));
            var stands = new Figure(Me, Here, size);   // (as they stand: their bones at rest)
            var bones = Enumerable.Range(0, two.Mine.Pose->ModelPose.Length).Select(i => two.Mine.Pose->Skeleton->Bones[i].Name.String!).ToArray();
            var from = bones.Select(b => Quaternion.Normalize(two.Mine.TurnOf(b) * Quaternion.Inverse(stands.TurnOf(b)))).ToArray();
            for(var i = 1; i < bones.Length; i++) {
                int parent = two.Mine.Pose->Skeleton->ParentIndices[i];
                if(bones[i] != "n_hara") lengths = MathF.Max(lengths, MathF.Abs(Vector3.Distance(two.Mine.At(bones[i]), two.Mine.At(bones[parent])) - Vector3.Distance(stands.At(bones[i]), stands.At(bones[parent]))));
                var other = mirror && bones[i][^2..] is "_l" or "_r" ? bones[i][..^1] + (bones[i][^1] == 'l' ? 'r' : 'l') : bones[i];
                var at = Array.IndexOf(names, mirror ? other : bones[i]);
                if(at < 0 || poses[n / 2][at].LengthSquared() < .5f) continue;
                var want = poses[n / 2][at];
                if(mirror) want = new(want.X, -want.Y, -want.Z, want.W);
                turned = MathF.Max(turned, 1 - MathF.Abs(Quaternion.Dot(Quaternion.Inverse(from[parent]) * from[i], Quaternion.Normalize(want))));
            }
            var lies = hips[n / 2] * Math.Clamp(size, .35f, 1.7f);
            if(mirror) lies.X = -lies.X;
            placed = MathF.Max(placed, Vector3.Distance(two.Mine.At("n_hara") - Here, lies));
        }
        Check("knocked down, they lie as the floor poses have it, at their own lengths", turned < 1e-5f && lengths < 5e-6f && placed < 1e-4f, $"turned {turned}, lengths {lengths} m, hips {placed} m");
    }

    // ---------------------------------------------------------------- for two builds

    /// <summary>Each way of carrying, each way of hanging loose, falling, getting up and lying: on people who move, are put elsewhere, and after a reload.</summary>
    private static void Limps() {
        NoGame();
        bits = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        float[] sizes = [.6f, 1, 1.4f];
        string[] joints = ["j_sebo_a", "j_ude_a_l", "j_ude_a_r", "j_ude_b_l", "j_ude_b_r", "j_asi_a_l", "j_asi_a_r", "j_asi_b_l", "j_asi_b_r"];
        // (one with the game's walk on them, starting again halfway: the plugin loaded anew)
        void Play(string name, float mine, float theirs, float seconds, Action<Two>? begun, Action<Two, float> pose, bool walks = true) {
            Scene(name);
            var from = 0f;
            foreach(var part in new[] { seconds, 1.2f }) {
                var two = new Two(mine, theirs, 0);
                ((System.Diagnostics.Stopwatch)h.Get("clock")!).Stop();   // (a slow machine isn't a moment away)
                begun?.Invoke(two);
                two.Go((int)(part / Dt), t => {
                    var time = from + t.Time;
                    var (at, yaw) = walks ? Walked(time) : (default, 0);
                    foreach(var body in new[] { t.Mine, t.Theirs }) {
                        body.Go(Here + at, body == t.Mine ? yaw : yaw + 35);   // (never quite half a turn to go: rounding would say which way round)
                        var swung = new OldPose(body);
                        for(var j = 0; j < joints.Length; j++)
                            swung.Rotate(joints[j], swung.At(joints[j]), Quaternion.CreateFromAxisAngle(Vector3.UnitX, (joints[j].EndsWith('l') ? .4f : -.4f) * (j == 0 ? .2f : 1) * MathF.Sin(time * 6 + (joints[j].Contains("asi") ? 3 : 0))));
                        swung.Bones.CopyTo(new Span<hkQsTransformf>(body.Pose->ModelPose.Data, body.Pose->ModelPose.Length));
                    }
                    pose(t, time);
                });
                from += part;
            }
        }

        for(var kind = 0; kind < 15; kind++)
            foreach(var n in new[] { 0, 1 }) {
                float mine = sizes[(kind + n) % 3], theirs = sizes[(kind + 2 * n + 1) % 3];
                Play($"carried way {kind}, {mine} and {theirs}", mine, theirs, 3.4f, null, (t, time) => {
                    h.Going("Carries", "no such field", (object)new object?[] { Me.Address, Pal.Address, kind, Math.Clamp(time * 3, 0, 1), .5f + .5f * MathF.Sin(time), mine, kind == 6,
                        t.Mine.At("n_root") + new Vector3(.1f, .15f, -.6f), Quaternion.CreateFromYawPitchRoll(.3f, -1.4f, 0), true, null });
                    h.Call("carryPoser.ApplyCarry");
                });
                h.Going("Carries", "no such field");
            }

        const int all = 1 | 2 | 8 | 16 | 64 | 128 | 256 | 512;
        for(var style = 0; style < 7; style++)
            foreach(var strength in new[] { .3f, 1, 2 }) {
                var size = sizes[(style + (int)(strength * 2)) % 3];
                Play($"loose limbs, style {style} by {strength}, size {size}", size, 1, 3.4f, null, (t, time) =>
                    h.Call("dangles.DangleOne", Me.Address, all, Enumerable.Repeat(strength, 11).ToArray(), (double)(100 + time), h.Get("dangles.looseRuns"), style, true));
            }

        var deaths = ((Array)Headless.Kind("FightData")!.GetField("Deaths", Headless.Any)!.GetValue(null)!).Length;
        for(var n = 0; n < 2 * deaths; n++) {
            var side = Headless.New("FightRules+FightSide", ("DownPose", n / 2), ("DownMirror", n % 2 == 1), ("DownAt", 100.1), ("Down", true));
            Play($"knocked down {n / 2}{(n % 2 == 1 ? ", the other way round" : "")}", sizes[n % 3], 1, 3, null, (t, time) => {
                if(time > 2.4f && (bool)Headless.Field(side.GetType(), "Down")!.GetValue(side)!) { Headless.Set(side, "Down", false); Headless.Set(side, "UpAt", 100.0 + time); }
                h.Call("fight.PoseFighter", Me.Address, side, 100.0 + time);
            }, false);
        }

        var ways = Enum.GetNames(Headless.Kind("RpOutPose")!.GetNestedType("Way", Headless.Any)!);
        for(var n = 0; n < 2 * ways.Length; n++) {
            var time = 0.0;
            Play($"passed out {ways[n / 2]}{(n % 2 == 1 ? ", the other way round" : "")}", sizes[n % 3], 1, 9, _ => {
                h["passedOut.<clock>P"] = (Func<double>)(() => 100 + time);
                var body = Headless.New("OutBody", ("Stage", 0), ("Way", n / 2), ("Mirror", n % 2 == 1), ("At", 100 + time), ("Shift", new Vector2(0, .1f)));
                h["tipsiness.seed"] = 7;   // (they breathe by it: a new one each start)
                h["passedOut.mine"] = body;
                h.Put("passedOut.shown", Me.Address, body);
            }, (_, at) => {
                time = at;
                var body = h.Get("passedOut.mine")!;
                var stage = Enum.Parse(Headless.Field(body.GetType(), "Stage")!.FieldType, at < 4 ? "Going" : at < 5 ? "Out" : "Waking");
                if(!Equals(Headless.Field(body.GetType(), "Stage")!.GetValue(body), stage)) { Headless.Set(body, "Stage", stage); Headless.Set(body, "At", 100 + time); }
                h.Call("passedOut.Pose");
            }, false);
        }
    }
}
