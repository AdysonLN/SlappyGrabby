using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy.Tests;

/// <summary>A pair of hands of one build on a swinging arm, posed by the plugin and by the sums it had before (FingersWas), frame by frame.</summary>
internal abstract unsafe class FingerReplay : Replay {
    // (palm lengths, a right hand's: x along the fingers, y out of the palm, z to the index side. Thumb, index, middle, ring, little)
    private static readonly string[] Digits = ["oya", "hito", "naka", "kusu", "ko"];
    private static readonly Vector3[] Roots = [new(.29f, .11f, .27f), new(.985f, -.012f, .236f), new(1, 0, 0), new(.985f, -.006f, -.232f), new(.945f, .008f, -.478f)];
    private static readonly float[] First = [.76f, .52f, .57f, .53f, .42f];
    /// <param name="Tips">The fingers' last joints have bones.</param>
    /// <param name="Thumb">0: none, 2 or 3 of its joints have bones.</param>
    private protected sealed record Build(string Name, float Palm, bool Tips, int Thumb);
    private static readonly Build[] Builds = [new("tall", .096f, true, 2), new("small", .043f, false, 2), new("large", .125f, true, 3), new("no thumb", .08f, true, 0)];

    protected Headless h = null!;
    private protected FingersWas.Bone[] rest = null!;
    private protected FingersWas was = null!;
    private protected int side;
    private protected float palm, dt;
    protected object body = null!, view = null!;
    protected object Raw => Pointer.Box(pose, typeof(hkaPose*));
    protected nint actor;
    private hkaPose* pose;

    /// <summary>What's asked of the plugin at this moment (seconds), and the same of the old sums.</summary>
    protected abstract void Ask(float t, HashSet<int> touched);
    protected virtual void Begin() { }
    protected virtual string Said() => string.Empty;

    protected override string Play(int fps) {
        var worst = (Mm: 0f, Degrees: 0f, Where: "nowhere");
        float step = 0, stepWas = 0;
        var frames = 0;
        var said = new List<string>();
        foreach(var build in Builds) for(side = 0; side < 2; side++) {
            var who = Headless.Someone(string.Empty, 0, default);
            actor = who.Address;
            Headless.Around(who);
            h = Headless.Start();
            Headless.Answer("IGameGui.WorldToScreen", args => { args[1] = Vector2.Zero; return true; });
            (dt, palm) = (1f / fps, build.Palm);
            rest = Made(build, side);
            var (at, _) = Figure.Make(rest.Select(b => (b.Name, b.On, b.At, b.Turn)).ToArray());
            pose = (hkaPose*)at;
            view = Headless.View(Pointer.Box(pose, typeof(hkaPose*)));
            Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            var rig = Headless.Kind("Skeletons")!.GetMethod("Of", Headless.Any, [Headless.Kind("PoseView")!])!.Invoke(null, [view])!;
            rig.GetType().GetMethod("PrepareArms", Headless.Any)!.Invoke(rig, null);
            body = h.Call("HandBody", actor)!;
            was = new(rest, side);
            Begin();
            (Vector3[] Now, Vector3[] Was)? last = null;
            for(var i = 0; i <= 2 * fps; i++) {
                var t = (float)i / fps;
                h.Call("BoneUpdate");
                h["lastDt"] = h["lastDtReal"] = dt;
                h["inBoneUpdate"] = true;
                Swing(t);
                for(var b = 0; b < rest.Length; b++) pose->ModelPose.Data[b] = Figure.Bone(was.At[b], was.Turn[b]);
                var touched = new HashSet<int>();
                Ask(t, touched);
                h["inBoneUpdate"] = false;
                var now = new Vector3[rest.Length];
                for(var b = 0; b < rest.Length; b++) {
                    var (p, q) = (pose->ModelPose.Data[b].Translation, pose->ModelPose.Data[b].Rotation);
                    now[b] = new(p.X, p.Y, p.Z);
                    var turn = Quaternion.Inverse(was.Turn[b]) * new Quaternion(q.X, q.Y, q.Z, q.W);
                    var off = (Mm: Vector3.Distance(now[b], was.At[b]) * 1000, Degrees: 2 * MathF.Atan2(new Vector3(turn.X, turn.Y, turn.Z).Length(), MathF.Abs(turn.W)) * 180 / MathF.PI);
                    if(!float.IsFinite(off.Mm + off.Degrees)) throw new InvalidDataException($"{build.Name} {rest[b].Name}, frame {i}: not a number");
                    if(MathF.Max(off.Mm, off.Degrees * 2) > MathF.Max(worst.Mm, worst.Degrees * 2)) worst = (off.Mm, off.Degrees, $"{build.Name} {rest[b].Name} frame {i}");
                    if(last is not { } had) continue;
                    step = MathF.Max(step, Vector3.Distance(now[b], had.Now[b]) * 1000);
                    stepWas = MathF.Max(stepWas, Vector3.Distance(was.At[b], had.Was[b]) * 1000);
                }
                last = (now, (Vector3[])was.At.Clone());
                frames++;
            }
            if(Said() is { Length: > 0 } more) said.Add(more);
        }
        var report = $"{frames} frames, worst {worst.Mm:G3} mm and {worst.Degrees:G3} degrees ({worst.Where}), largest step {stepWas:G4} to {step:G4} mm{string.Concat(said.Distinct().Select(m => ", " + m))}";
        if(worst.Mm > 1 || worst.Degrees > .5f || step > stepWas + 1) throw new InvalidDataException(report);
        return report;
    }

    /// <summary>The arm swung about and the hand turned, the fingers played with: never where the solve would have them.</summary>
    private void Swing(float t) {
        for(var i = 0; i < rest.Length; i++) (was.At[i], was.Turn[i]) = (rest[i].At, rest[i].Turn);
        foreach(var bone in new[] { "j_ude_a", "j_ude_b", "j_te" }) {
            var i = was.Index(bone);
            was.Rotate(i, was.At[i], Quaternion.CreateFromYawPitchRoll(.9f * MathF.Sin(2.3f * t + i), .7f * MathF.Sin(1.7f * t + 2 * i), .8f * MathF.Cos(2.9f * t + i)));
        }
        for(var i = was.Index("n_hte") + 1; i < rest.Length; i++)
            was.Rotate(i, was.At[i], Quaternion.CreateFromYawPitchRoll(.3f * MathF.Sin(5 * t + i), .4f * MathF.Sin(3 * t + 2 * i), .3f * MathF.Cos(4 * t + i)));
    }

    /// <summary>The arm out to the front, the palm in and the thumb up; each joint's axes some way of its own, but for the last ones, which are as the joint before.</summary>
    private static FingersWas.Bone[] Made(Build build, int side) {
        var out_ = side == 0 ? 1f : -1f;
        var s = side == 0 ? "l" : "r";
        var bones = new List<FingersWas.Bone>();
        Vector3 wrist = new(out_ * .22f, 1.2f, .45f);
        Vector3 InHand(Vector3 v) => new(-out_ * v.Y, v.Z, v.X);
        void Add(string name, string on, Vector3 at, bool own = true) {
            var up = bones.FindIndex(b => b.Name == on);
            var n = bones.Count;
            bones.Add(new(name, up, at, own ? Quaternion.CreateFromYawPitchRoll(n * .7f, n * .45f, n * 1.1f) : bones[up].Turn));
        }
        Add("n_root", "", default);
        Add("j_sebo_c", "n_root", new(0, 1.25f, -.02f));
        Add($"j_sako_{s}", "j_sebo_c", new(out_ * .03f, 1.38f, -.01f));
        Add($"j_ude_a_{s}", $"j_sako_{s}", new(out_ * .16f, 1.35f, 0));
        Add($"j_ude_b_{s}", $"j_ude_a_{s}", new(out_ * .24f, 1.12f, .2f));
        Add($"j_te_{s}", $"j_ude_b_{s}", wrist);
        Add($"n_hte_{s}", $"j_te_{s}", wrist);
        for(var f = 0; f < 5; f++) {
            if(f == 0 && build.Thumb == 0) continue;
            var way = InHand(Vector3.Normalize(f == 0 ? new(.62f, .20f, .74f) : new(.99f, .10f, 0))) * build.Palm;
            var root = wrist + InHand(Roots[f]) * build.Palm;
            Add($"j_{Digits[f]}_a_{s}", $"n_hte_{s}", root);
            Add($"j_{Digits[f]}_b_{s}", $"j_{Digits[f]}_a_{s}", root + way * First[f]);
            if(f == 0 ? build.Thumb == 3 : build.Tips) Add($"iv_{Digits[f]}_c_{s}", $"j_{Digits[f]}_b_{s}", root + way * (First[f] * 1.56f), own: false);
        }
        return bones.ToArray();
    }

    // ---- the plugin's own numbers

    protected static T Its<T>(string type, string field) => (T)Headless.Field(Headless.Kind(type)!, field)!.GetValue(null)!;
    protected static object Of(object on, string field) => Headless.Field(on.GetType(), field)!.GetValue(on)!;
    protected static float Wave(float t, float low, float high, float speed) => low + (high - low) * (.5f - .5f * MathF.Cos(speed * t));
}

/// <summary>A sign's fingers, one melting into the next.</summary>
internal sealed class SignFingers : FingerReplay {
    protected override void Ask(float t, HashSet<int> touched) {
        var shapes = Its<Dictionary<string, float[]>>("SignTables", "BuiltInSignShapes").OrderBy(s => s.Key).Select(s => s.Value).ToArray();
        var at = t * 6;
        var (one, next) = (shapes[(int)at % shapes.Length], shapes[((int)at + 1) % shapes.Length]);
        var shape = one.Zip(next, (a, b) => a + (b - a) * (at - MathF.Floor(at))).ToArray();
        h.Call("handPoser.PoseSignFingers", body, view, side, shape, touched);
        was.PutFingers(shape, Its<string[]>("FingerShape", "SignJoints"));
    }
}

/// <summary>Round a bar and then a cup, thin to thick and back, over the jump the thumb and the flat hand take.</summary>
internal sealed class RoundBySize : FingerReplay {
    private static FingersWas.Row[] Rows(string name) => ((IEnumerable)Headless.Field(Headless.Kind("GripTables")!, name)!.GetValue(null)!).Cast<object>().Select(r => {
        T Get<T>(string what) => (T)r.GetType().GetProperty(what)!.GetValue(r)!;
        return new FingersWas.Row(Get<float>("Size"), Get<float[]>("Bones"), Get<float[]>("ThumbAlong"), Get<float[]>("Place"));
    }).ToArray();
    private readonly Dictionary<string, FingersWas.Row[]> rows = new[] { "BarRows3", "BarRows2", "CupRows3", "CupRows2" }.ToDictionary(n => n, Rows);
    private float place;

    protected override void Ask(float t, HashSet<int> touched) {
        var cup = t >= 1;
        var three = was.Index("iv_naka_c") >= 0;
        var wide = MathF.Exp(Wave(t % 1, MathF.Log(.02f), MathF.Log(cup ? 3f : 1.5f), 2 * MathF.PI));
        var along = side == 0;
        h.Call("handPoser.TableGrip", actor, body, view, side, touched, wide * 2.11f * palm, cup, dt, along);
        was.TableGrip(rows[$"{(cup ? "Cup" : "Bar")}Rows{(three ? 3 : 2)}"], Its<string[]>("GripTables", three ? "GripBones3" : "GripBones2"), wide * 2.11f * palm, cup, dt, along);
        var now = (float[])Headless.Kind("GripTables")!.GetMethod("GripPlaceAt", Headless.Any, [typeof(bool), typeof(float)])!.Invoke(null, [cup, wide])!;
        var (a, b, k) = FingersWas.Mix(rows[cup ? "CupRows3" : "BarRows3"], MathF.Log(wide));
        for(var i = 0; i < 5; i++) place = MathF.Max(place, MathF.Abs(now[i] - a.Place[i] - (b.Place[i] - a.Place[i]) * k));
        if(place > 1e-4f) throw new InvalidDataException($"its place is {place} off");
    }
    protected override string Said() => $"its place in the hand {place:G2} off";
}

/// <summary>As an example has them, opening and closing, the thumb left as aimed.</summary>
internal sealed class ExampleFingers : FingerReplay {
    protected override void Ask(float t, HashSet<int> touched) {
        var open = MathF.Max(0, Wave(t, -.2f, 1, 7));
        var joints = Its<(string, string, Vector3)[]>("PhonePoser", "PhoneJoints");
        h.Call("handPoser.PoseFingers", body, view, side, touched, open, joints, null);
        was.PoseFingers(joints, open, 1);
    }
}

/// <summary>Exactly as an example has them: a held hand, then a grip with its own thumb.</summary>
internal sealed class ExactFingers : FingerReplay {
    protected override void Ask(float t, HashSet<int> touched) {
        if(t < 1) {
            var shape = ((string, Quaternion)[])Headless.Kind("HandInHand")!.GetMethod("HoldShape", Headless.Any)!.Invoke(null, [t < .5f, side])!;
            h.Call("handPoser.ExactHand", body, view, side, shape, touched);
            was.ExactHand(shape);
            return;
        }
        h.Call("handPoser.GripFingersPose", body, view, side, touched, 0f, null);
        was.PoseFingers(Its<(string, string, Vector3)[]>("HandPoser", "GripJoints"), 0, 1);
        var thumb = Its<Quaternion[]>("HandPoser", side == 1 ? "ThumbPenisRight" : "ThumbPenisLeft");
        was.ExactHand([("j_oya_a", thumb[0]), ("j_oya_b", thumb[1])]);
    }
}

/// <summary>Closed tight round a strap: that grip, curled on in, the thumb out and in again.</summary>
internal sealed class StrapFingers : FingerReplay {
    protected override void Ask(float t, HashSet<int> touched) {
        var (curl, thumb) = (Wave(t, -20, 70, 5), t < 1 ? -16 : Wave(t, -60, 80, 4));
        h.Setting("LeashGripCurl", curl);
        h.Setting("LeashThumbCurl", thumb);
        h.Call("leashArms.LeashGripFingers", body, Raw, side, touched);
        was.PoseFingers(Its<(string, string, Vector3)[]>("HandPoser", "GripJoints"), 0, 1);
        var exact = Its<Quaternion[]>("HandPoser", side == 1 ? "ThumbPenisRight" : "ThumbPenisLeft");
        was.ExactHand([("j_oya_a", exact[0]), ("j_oya_b", exact[1])]);
        was.StrapCurl(curl, thumb);
    }
}

/// <summary>Two fingers' joints at spots that move, a hand without the last joints by its angles.</summary>
internal sealed class AimedFingers : FingerReplay {
    protected override void Ask(float t, HashSet<int> touched) {
        var (f, n, _, _) = was.Frame();
        Vector3 Spot(float along, float down) => was.At[was.Index("j_naka_a")] + (f * along + n * (down + .2f * MathF.Sin(6 * t))) * palm;
        var (middle, last, tip, beside) = (Spot(.45f, .3f), Spot(.7f, .55f), Spot(.75f, .85f), Vector3.Cross(f, n) * (.1f * palm));
        var (knuckle, bend, end) = (.6f + .3f * MathF.Sin(5 * t), .4f, .1f);
        h.Call("handPoser.FingeringHand", body, view, side, middle, last, tip, beside, knuckle, bend, end, touched);
        was.FingeringHand(Its<(string, Quaternion)[][]>("HandPoser", "FingerHandLocals")[side], middle, last, tip, beside, knuckle, bend, end);
    }
}

/// <summary>Closed onto a toy that comes nearer, gets thicker and goes off again: a bar, then the round of a base, only what's above the palm.</summary>
internal sealed class ToyFingers : FingerReplay {
    private readonly float[] now = new float[4], before = new float[4];
    private float off, most;

    protected override void Begin() { Array.Clear(now); Array.Clear(before); }

    protected override void Ask(float t, HashSet<int> touched) {
        var (f, n, across, _) = was.Frame();
        var cup = t >= 1;
        var radius = Wave(t, .1f, .5f, 4) * palm;
        var way = Vector3.Normalize(cup ? n + .2f * f : across + .25f * f);
        var at = was.At[was.Index("j_naka_a")] + n * (cup ? .1f * palm : Wave(t, .05f, .6f, 6.5f) * palm + radius) + f * (cup ? -.1f : .3f) * palm;
        var from = cup ? -.002f : float.NegativeInfinity;
        h.Call("toyPosing.ToyWrapFingers", body, view, side, touched, now, new Ape.Posing.AxialSurface(at, way, radius, 0, 0, 0, from, float.PositiveInfinity), dt);
        was.ToyWrap(at, way, radius, from, dt, before);
        for(var i = 0; i < 4; i++) (off, most) = (MathF.Max(off, MathF.Abs(now[i] - before[i])), MathF.Max(most, MathF.Abs(before[i])));
    }
    protected override string Said() => $"curls {off:G2} off (up to {most:G2})";
}

/// <summary>Each finger closed onto a shaft that comes nearer, gets thicker and goes off again, or onto rounded skin that does. Every other time by the hand's own
/// skin, the rest by its joints.</summary>
internal abstract class Closing : FingerReplay {
    private object hold = null!, solve = null!, contact = null!;
    private readonly List<(int Digit, bool OnTip, int Bone, Vector3 Local)> own = [];
    private float opened, gapOff;
    private bool bySkin, tuned;
    private int hands;
    protected abstract bool Shaft { get; }

    protected override void Begin() {
        (bySkin, tuned) = (hands / 2 % 2 == 0, hands % 4 >= 2);
        hands++;
        h.Setting("ThumbSpread", tuned ? 8f : 0f);
        h.Setting("ThumbLift", tuned ? -6f : 0f);
        h.Setting("ThumbTwist", tuned ? 12f : 0f);
        h.Setting("ThumbHinge", tuned ? 15f : 0f);
        h.Setting("PenisAdaptiveGrip", tuned);
        var zones = ((IEnumerable)Its<object>("ZoneDef", "All")).Cast<object>().ToArray();
        var zone = Array.FindIndex(zones, z => (Headless.Field(z.GetType(), "Kind") is { } k ? k.GetValue(z) : z.GetType().GetProperty("Kind")!.GetValue(z))!.ToString() == (Shaft ? "Penis" : "Skin"));
        hold = Headless.New("HandHold", ("Side", side), ("Actor", actor), ("Zone", zone));
        solve = ((Array)Headless.Kind("HandSolve")!.GetMethod("Both")!.Invoke(null, null)!).GetValue(side)!;
        contact = Of(solve, "Contact");
        var set = Of(solve, "Set");
        Headless.Set(set, "Body", body);
        Headless.Set(set, "Pose", view);
        foreach(var (field, value) in new (string, object?)[] { ("Hold", hold), ("Side", side), ("HandDelta", Matrix4x4.Identity), ("FingerThick", .08f * palm) }) Headless.Set(solve, field, value);
        own.Clear();
        if(!bySkin) return;
        var cloud = Headless.New("SkinCloud", ("Done", true));
        var points = ((IList[])Headless.Field(cloud.GetType(), "Hand")!.GetValue(cloud)!)[side];
        string[] digits = ["hito", "naka", "kusu", "ko", "oya"];
        for(var d = 0; d < 5; d++) foreach(var (name, tip) in new[] { ("j_{0}_a", false), ("j_{0}_b", true) }) {
            var bone = was.Index(string.Format(name, digits[d]));
            if(bone < 0) continue;
            for(var k = 0; k < 12; k++) {
                // (rings of four round the bone's way on)
                var (sin, cos) = MathF.SinCos(k * MathF.PI / 2);
                var next = was.Index($"j_{digits[d]}_b");
                var way = rest[next].At - rest[was.Index($"j_{digits[d]}_a")].At;
                var (u, v) = (Vector3.Normalize(Vector3.Cross(way, Vector3.UnitX + .1f * Vector3.UnitY)), Vector3.Normalize(Vector3.Cross(way, Vector3.Cross(way, Vector3.UnitX + .1f * Vector3.UnitY))));
                var local = Vector3.Transform(way * (.3f + .3f * (k / 4)) + (u * cos + v * sin) * (.08f * palm), Quaternion.Inverse(rest[bone].Turn));
                own.Add((d, tip, bone, local));
                points.Add(Headless.New("HandPoint", ("Top", rest[bone].Name), ("Bones", new[] { rest[bone].Name }), ("Locals", new[] { local }), ("Weights", new[] { 1f })));
            }
        }
        ((IDictionary)h.Get("skins.there")!)[actor] = cloud;
    }

    protected override void Ask(float t, HashSet<int> touched) {
        var (f, n, across, _) = was.Frame();
        var middle = was.At[was.Index("j_naka_a")];
        var off = Wave(t, .16f, .75f, 6.5f) * palm;                                // (from right at the knuckles to out of reach)
        var radius = Wave(t, .12f, .4f, 4) * palm;
        Func<Vector3, float> gap;
        Headless.Set(Of(solve, "Set"), "Touched", touched);
        if(Shaft) {
            var way = Vector3.Normalize(across + .25f * f);
            var at = middle + n * (off + radius) + f * (.25f * palm);
            var tube = Activator.CreateInstance(Headless.Kind("Tube")!, at, way, radius)!;
            foreach(var (name, value) in new[] { ("Slope", .2f), ("Below", .1f * radius), ("Above", .15f * radius) }) tube.GetType().GetProperty(name)!.SetValue(tube, value);
            Headless.Set(solve, "Tube", tube);
            gap = p => {
                var along = Vector3.Dot(p - at, way);
                return (p - at - way * along).Length() - MathF.Max(.002f, Math.Clamp(radius + .2f * along, .9f * radius, 1.15f * radius));
            };
        } else {
            // (a ball's skin: what the plugin asks itself, not APE)
            contact.GetType().GetMethod("Begin")!.Invoke(contact, [hold]);
            contact.GetType().GetMethod("Clear")!.Invoke(contact, null);
            var round = 2 * palm;
            var centre = middle + n * (off + round);
            for(var i = -6; i <= 6; i++) for(var k = -6; k <= 6; k++) {
                var facing = Vector3.Normalize(-n + f * (i * .09f) + across * (k * .09f));
                contact.GetType().GetMethod("Add")!.Invoke(contact, [centre + facing * round, facing]);
            }
            contact.GetType().GetMethod("Touch")!.Invoke(contact, null);
            gap = null!;
        }
        var laid = !Shaft && (bool)h.Get("handDemo.Now.Thumb")!;   // (the open hand on skin: its thumb level with the palm first)
        // (the old search has the skin from the plugin's own patch: what's compared is the search)
        var turn = ((int)h.Get("renderFrame")! + side) % 2 == 0;
        var how = new FingersWas.Wrap(Shaft ? (Vector3)Of(Of(solve, "Tube"), "At") : default, Shaft ? (Vector3)Of(Of(solve, "Tube"), "Dir") : default, Shaft && tuned, .08f * palm,
            tuned ? 8 : 0, tuned ? -6 : 0, tuned ? 12 : 0, tuned ? 15 : 0, 20, laid ? (float)h.Get("handDemo.Now.ThumbSpread")! : null);
        List<(Vector3, bool)> Skin(FingersWas hand, int digit) => own.Where(p => p.Digit == digit).Select(p => (hand.At[p.Bone] + Vector3.Transform(p.Local, hand.Turn[p.Bone]), p.OnTip)).ToList();
        was.WrapFingers(how, gap ?? new Slow(contact).Gap, Skin, turn, dt);
        h.Call("handPoser.WrapFingers", solve);
        var curls = (float[])Headless.HandValue(hold, "Curl")!;
        for(var i = 0; i < 5; i++) {
            gapOff = MathF.Max(gapOff, MathF.Abs(curls[i] - was.Curl[i]));
            opened = MathF.Max(opened, MathF.Abs(curls[i]));
        }
        if(gapOff > .01f) throw new InvalidDataException($"a curl is {gapOff} off");
    }
    protected override string Said() => $"curls {gapOff:G2} off (up to {opened:G2})";

    /// <summary>The skin asked the plugin's way.</summary>
    private sealed class Slow(object contact) {
        private delegate float Asks(in Ape.Posing.HandPatch patch, Vector3 at);
        private readonly Func<Ape.Posing.HandPatch> patch = contact.GetType().GetMethod("Patch")!.CreateDelegate<Func<Ape.Posing.HandPatch>>(contact);
        private readonly Asks asks = contact.GetType().GetMethod("FingerGap")!.CreateDelegate<Asks>(contact);
        internal float Gap(Vector3 at) { var now = patch(); return asks(now, at); }
    }
}
internal sealed class ClosingOnShaft : Closing { protected override bool Shaft => true; }
internal sealed class ClosingOnSkin : Closing { protected override bool Shaft => false; }
