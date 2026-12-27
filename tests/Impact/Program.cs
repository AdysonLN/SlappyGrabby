using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;
using SceneObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;

namespace GrabbySlappy.Tests;

// A slap from the click till the arm's home, an aimed punch or kick, and the spot two hands meet at: the built plugin's beside the sums that were
// there before (Before.cs), on arms made up here - either side, small and big, straight ones too.
internal static unsafe partial class Program {
    private const float Far = .46f * .999f;   // (m, of the arm it's worked out with: a nearly straight one)
    private static int failed;
    private static Headless h = null!;
    private static object handPoser = null!, fight = null!;
    private static IPlayerCharacter me = null!, pal = null!;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    // ---- skeletons

    private static T* Zeroed<T>(int count = 1) where T : unmanaged {
        var size = (nuint)(sizeof(T) * count);
        var at = (T*)NativeMemory.AlignedAlloc(size, 16);
        NativeMemory.Clear(at, size);
        return at;
    }

    private static readonly Dictionary<string, nint> texts = new();
    private static nint Text(string text) {
        if(texts.TryGetValue(text, out var at)) return at;
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        var to = Zeroed<byte>(bytes.Length);   // (the lowest bit's a flag)
        bytes.CopyTo(new Span<byte>(to, bytes.Length));
        return texts[text] = (nint)to;
    }

    private static readonly string[] Joints = ["hito", "naka", "kusu", "ko"];
    private static readonly (string Name, int Parent)[] Bones = Named().ToArray();
    private static IEnumerable<(string, int)> Named() {
        yield return ("n_root", -1);
        yield return ("j_sebo_c", 0);
        foreach(var (s, first) in new[] { ("l", 2), ("r", 17) }) {
            yield return ("j_ude_a_" + s, 1);
            yield return ("j_ude_b_" + s, first);
            yield return ("j_te_" + s, first + 1);
            for(var i = 0; i < 4; i++) {
                yield return ($"j_{Joints[i]}_a_{s}", first + 2);
                yield return ($"j_{Joints[i]}_b_{s}", first + 3 + i * 3);
                yield return ($"iv_{Joints[i]}_c_{s}", first + 4 + i * 3);
            }
        }
    }

    /// <summary>Somebody with a chest and two arms, down to the fingers' last joints.</summary>
    private sealed class Skel {
        public readonly hkaPose* Pose = Zeroed<hkaPose>();
        public readonly Skeleton* Drawn = Zeroed<Skeleton>();

        public Skel() {
            var skeleton = Zeroed<hkaSkeleton>();
            skeleton->Bones.Data = Zeroed<hkaBone>(Bones.Length);
            skeleton->ReferencePose.Data = Zeroed<hkQsTransformf>(Bones.Length);
            skeleton->ParentIndices.Data = Zeroed<short>(Bones.Length);
            skeleton->Bones.Length = skeleton->ReferencePose.Length = skeleton->ParentIndices.Length = Bones.Length;
            Pose->Skeleton = skeleton;
            Pose->ModelPose.Data = Zeroed<hkQsTransformf>(Bones.Length);
            Pose->ModelPose.Length = Pose->LocalPose.Length = Bones.Length;
            Pose->ModelInSync = 1;
            for(var i = 0; i < Bones.Length; i++) {
                *(nint*)&skeleton->Bones.Data[i].Name = Text(Bones[i].Name);
                skeleton->ParentIndices.Data[i] = (short)Bones[i].Parent;
                this[i] = (new(0, i * .01f, 0), Quaternion.Identity);
                skeleton->ReferencePose.Data[i] = Pose->ModelPose.Data[i];
            }
            var part = Zeroed<PartialSkeleton>();
            part->HavokPoses[0] = (ulong)Pose;
            Drawn->PartialSkeletons = part;
            Drawn->PartialSkeletonCount = 1;
            Stand(Vector3.Zero, Quaternion.Identity, 1);
        }

        public void Stand(Vector3 at, Quaternion turn, float size) {
            Drawn->Transform.Position = at;
            Drawn->Transform.Rotation = turn;
            Drawn->Transform.Scale = new Vector3(size);
        }

        public (Vector3 At, Quaternion Turn) this[int bone] {
            get { ref var t = ref Pose->ModelPose.Data[bone]; return (new(t.Translation.X, t.Translation.Y, t.Translation.Z), new(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W)); }
            set {
                ref var t = ref Pose->ModelPose.Data[bone];
                (t.Translation.X, t.Translation.Y, t.Translation.Z) = (value.At.X, value.At.Y, value.At.Z);
                (t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) = (value.Turn.X, value.Turn.Y, value.Turn.Z, value.Turn.W);
                (t.Scale.X, t.Scale.Y, t.Scale.Z) = (1, 1, 1);
            }
        }

        public void Rotate(int root, Vector3 pivot, Quaternion turn) {
            for(var i = root; i < Bones.Length; i++) {
                var up = i;
                while(up > root) up = Bones[up].Parent;
                if(up == root) this[i] = (pivot + Vector3.Transform(this[i].At - pivot, turn), Quaternion.Normalize(turn * this[i].Turn));
            }
        }
    }

    [UnmanagedCallersOnly] private static hkQsTransformf* ModelBone(hkaPose* pose, int bone, int propagate) => pose->ModelPose.Data + bone;
    [UnmanagedCallersOnly] private static uint IsCharacter(nint one) => (uint)SceneObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static uint IsHuman(nint one) => (uint)CharacterBase.ModelType.Human;

    private static void Draw(nint who, Skel as_) {
        var draw = (CharacterBase*)Zeroed<FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human>();
        var table = (SceneObject.ObjectVirtualTable*)Zeroed<CharacterBase.CharacterBaseVirtualTable>();
        *(nint*)&table->GetObjectType = (nint)(delegate* unmanaged<nint, uint>)&IsCharacter;
        *(nint*)&((CharacterBase.CharacterBaseVirtualTable*)table)->GetModelType = (nint)(delegate* unmanaged<nint, uint>)&IsHuman;
        ((SceneObject*)draw)->VirtualTable = table;
        draw->Skeleton = as_.Drawn;
        ((GameObject*)who)->DrawObject = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)draw;
    }

    // ---- made-up arms

    private static readonly Random random = new(5);
    private static float Some(float from, float to) => from + random.NextSingle() * (to - from);
    private static Vector3 Any() { while(true) { var v = new Vector3(Some(-1, 1), Some(-1, 1), Some(-1, 1)); if(v.Length() is > .1f and < 1) return Vector3.Normalize(v); } }
    private static Vector3 Square(Vector3 to, Vector3 toward) { var v = toward - to * Vector3.Dot(toward, to); return v.Length() > 1e-3f ? Vector3.Normalize(v) : Square(to, Any()); }
    private static Quaternion Frame(Vector3 x, Vector3 y) {
        var z = Vector3.Cross(x, y);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }
    private static float Degrees(Quaternion a, Quaternion b) { var d = Quaternion.Normalize(Quaternion.Inverse(a) * b); return 2 * MathF.Atan2(new Vector3(d.X, d.Y, d.Z).Length(), MathF.Abs(d.W)) * 180 / MathF.PI; }

    private static int First(int side) => side == 0 ? 2 : 17;

    /// <summary>An arm with its hand flat on something: how far the wrist is from the shoulder (of the arm's length), its size. Given: the way out of the skin.</summary>
    private static Vector3 Put(Skel on, int side, float reach, float size) {
        var first = First(side);
        var shoulder = new Vector3(side == 0 ? .13f : -.13f, 1.33f, Some(-.03f, .03f)) * size;
        var to = Any();
        to = Vector3.Normalize(to with { Z = MathF.Abs(to.Z) + .2f, Y = to.Y - .4f });
        float a = .245f * size, b = .215f * size, c = reach * (a + b);
        var down = Math.Clamp((a * a + c * c - b * b) / (2 * a * c), -1, 1);
        var elbow = shoulder + (to * down + Square(to, new(side == 0 ? .6f : -.6f, -1, Some(-1, .2f))) * MathF.Sqrt(1 - down * down)) * a;
        var wrist = shoulder + to * c;
        var fore = Vector3.Normalize(wrist - elbow);
        // (bent to all sides, as wrists go)
        var fingers = Vector3.Normalize(fore + Square(fore, Any()) * Some(0, 1.2f));
        var palm = Square(fingers, Any());
        var thumb = Vector3.Cross(fingers, palm) * (side == 0 ? -1 : 1);   // (PalmOf: out of the palm, for either hand)
        on[1] = (new Vector3(0, 1.3f, 0) * size, Quaternion.Normalize(new(Some(-1, 1), Some(-1, 1), Some(-1, 1), 1)));
        on[first] = (shoulder, Frame(Vector3.Normalize(elbow - shoulder), Square(elbow - shoulder is var u ? Vector3.Normalize(u) : u, Any())));
        on[first + 1] = (elbow, Frame(fore, Square(fore, Any())));
        on[first + 2] = (wrist, Frame(fingers, palm));
        for(var i = 0; i < 4; i++) {
            var at = wrist + (fingers * (.085f - .004f * MathF.Abs(i - 1)) + thumb * (.03f - .02f * i)) * size;
            for(var j = 0; j < 3; j++) on[first + 3 + i * 3 + j] = (at + fingers * .035f * j * size, Frame(fingers, palm));
        }
        return Vector3.Normalize(-palm + Any() * Some(0, .7f));
    }

    private static void Copy(Skel from, Skel to) { for(var i = 0; i < Bones.Length; i++) to[i] = from[i]; }

    private static Type Of(string type) => Headless.Dll.GetType("GrabbySlappy." + type, true)!;
    private static object Boxed(Skel of) => Pointer.Box(of.Pose, typeof(hkaPose*));
    private static object? In(object one, string field) => Headless.Field(one.GetType(), field)!.GetValue(one);
    private static MethodInfo How(string type, string name) => Of(type).GetMethods(Headless.Any).Single(m => m.Name == name);

    // ---- slaps

    private static readonly string[] Parts = ["shoulder", "elbow", "wrist and hand", "fingertips"];

    /// <summary>One kind of arm, slap after slap, at any frame rate: how far any of its bones is off from where the old sum has it.</summary>
    private static void Slaps(string what, Func<float> reach, bool still, Func<string, float, bool> near) {
        MethodInfo swing = How("HandPoser", "SwingSlap"), curl = How("HandPoser", "Curl"), start = How("SlapSwing", "For"), step = How("SlapSwing", "Step"), bend = How("SlapSwing", "Fingers"), finger = How("Sided", "Finger");
        var (arm, now, then) = (new Skel(), new Skel(), new Skel());
        object bodyNow = Headless.New("Body"), bodyThen = Headless.New("Body");
        var (off, turned) = (new float[2, 4], new float[2, 4]);
        float most = 0, body = 0;
        int frames = 0, hits = 0, otherWay = 0;
        for(var run = 0; run < 400; run++) {
            var side = run & 1;
            var first = First(side);
            var size = Some(.55f, 1.6f);
            var outward = Put(arm, side, reach(), size);
            var heading = Quaternion.CreateFromYawPitchRoll(Some(-3, 3), Some(-.4f, .4f), Some(-.3f, .3f));
            var it = start.Invoke(null, [Enum.ToObject(Of("ZoneKind"), run % 3 == 0 ? 4 : 0), run * 7919, null])!;
            var kind = In(it, "kind")!;
            float K(string name) => (float)kind.GetType().GetProperty(name)!.GetValue(kind)!;
            var before = new SlapBefore(new(K("Speed"), K("Takes"), K("Strike"), K("Turn"), K("Stays"), K("Kick"), K("Back"), K("Round")));
            var dt = 1 / Some(25, 150);
            var hit = false;
            var before2 = new Vector3[2];
            for(var k = 0; k < 400; k++) {
                var (weight, lands) = ((float, bool))step.Invoke(it, [dt, hit])!;
                (before.Elapsed, before.After) = ((float)In(it, "elapsed")!, (float)In(it, "after")!);
                if(hit && weight <= 0) break;
                if(lands) hits++;
                hit |= lands;
                Copy(arm, now);
                // (whoever it is breathes, and the arm's put anew each frame)
                if(!still) {
                    var sway = Quaternion.CreateFromAxisAngle(Vector3.UnitX, .015f * MathF.Sin(k * dt * 6 + run)) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, .02f * MathF.Sin(k * dt * 4 + run));
                    now.Rotate(first, now[first].At, sway);
                    now.Rotate(first + 1, now[first + 1].At, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, .01f * MathF.Sin(k * dt * 5 + run)));
                    now.Rotate(first + 2, now[first + 2].At, Quaternion.CreateFromAxisAngle(Vector3.UnitX, .02f * MathF.Sin(k * dt * 7 + run)));
                }
                Copy(now, then);
                var a = (float)swing.Invoke(handPoser, [bodyNow, Boxed(now), side, it, hit, outward, heading, new HashSet<int>()])!;
                // (as it read them: before anything's turned)
                Vector3 wrist = then[first + 2].At, middle = then[first + 6].At, fingers = middle - wrist;
                var palm = Vector3.Normalize(Vector3.Cross(fingers, then[first + 3].At - then[first + 12].At)) * (side == 0 ? 1 : -1);
                var bent = (float)bend.Invoke(it, [hit])!;
                var b = before.Swing(side, hit, then[first].At, then[first + 1].At, wrist, palm, fingers, Vector3.Lerp(wrist, middle, .6f), outward, heading, p => {
                    foreach(var one in Joints) curl.Invoke(null, [bodyThen, Headless.Fit(Boxed(then), curl.GetParameters()[1].ParameterType), finger.Invoke(null, [one, side == 0 ? "l" : "r"]), p, bent, new HashSet<int>()]);
                }, (bone, at, by) => then.Rotate(first + bone, at, by));
                body = MathF.Max(body, MathF.Abs(a - b));
                for(var i = 0; i < 15; i++) {
                    var part = i < 3 ? i : i % 3 == 2 ? 3 : 2;
                    ref var worst = ref off[hit ? 1 : 0, part];
                    worst = MathF.Max(worst, Vector3.Distance(now[first + i].At, then[first + i].At) * 1000);
                    ref var by = ref turned[hit ? 1 : 0, part];
                    by = MathF.Max(by, Degrees(now[first + i].Turn, then[first + i].Turn));
                }
                most = MathF.Max(most, Vector3.Distance(now[first + 14].At, arm[first + 14].At));
                // (turned round where the old one didn't)
                if(k > 1 && Vector3.Distance(now[first + 6].At, before2[0]) > .001f && Vector3.Distance(then[first + 6].At, before2[1]) > .001f && Vector3.Dot(now[first + 6].At - before2[0], then[first + 6].At - before2[1]) < 0) otherWay++;
                before2 = [now[first + 6].At, then[first + 6].At];
                frames++;
            }
        }
        foreach(var at in new[] { 0, 1 }) Console.WriteLine($"     {what}, {(at == 0 ? "before the hit" : "from the hit on")}: " + string.Join(", ", Parts.Select((p, i) => $"{p} {off[at, i]:0.000} mm {turned[at, i]:0.000}°")));
        Check($"a slap with {what}: {frames} frames, {hits} hits, a hand up to {most * 100:0} cm away", hits == 400 && most > .2f && otherWay == 0 && body < 1e-6f, (hits, most, otherWay, body));
        Check($"...as it was worked out before", Enumerable.Range(0, 2).All(at => Enumerable.Range(0, 4).All(i => near("mm", off[at, i]) && near("degrees", turned[at, i]))));
    }

    /// <summary>A hand without its fingers' last joints: these don't bend, the rest goes on.</summary>
    private static void Hurt() {
        var swing = How("HandPoser", "SwingSlap");
        var it = How("SlapSwing", "For").Invoke(null, [Enum.ToObject(Of("ZoneKind"), 0), 3, null])!;
        var broken = new Skel();
        foreach(var bone in Enumerable.Range(0, Bones.Length).Where(b => Bones[b].Name.StartsWith("iv_"))) *(nint*)&broken.Pose->Skeleton->Bones.Data[bone].Name = Text("x" + bone);
        var outward = Put(broken, 0, .8f, 1);
        var was = broken[4].At;
        swing.Invoke(handPoser, [Headless.New("Body"), Boxed(broken), 0, it, false, outward, Quaternion.Identity, new HashSet<int>()]);
        Check("a hand without its fingers' last joints swings too", Vector3.Distance(was, broken[4].At) > .02f && float.IsFinite(broken[4].At.LengthSquared()), broken[4].At - was);
        // (an arm that's all in one spot, as one that isn't there)
        for(var i = 2; i < 17; i++) broken[i] = (new(0, 1, 0), Quaternion.Identity);
        swing.Invoke(handPoser, [Headless.New("Body"), Boxed(broken), 0, it, false, outward, Quaternion.Identity, new HashSet<int>()]);
        Check("an arm that's no length at all is left as it is", Enumerable.Range(2, 15).All(i => broken[i].At == new Vector3(0, 1, 0)));
    }

    // ---- punches and kicks

    private static void Aims() {
        var aim = How("Fight", "FightAim");
        var (now, then) = (new Skel(), new Skel());
        var body = Headless.New("Body");
        float off = 0, hair = 0;
        for(var run = 0; run < 4000; run++) {
            var side = run & 1;
            var first = First(side);
            var size = Some(.55f, 1.6f);
            Put(now, side, Some(.3f, Far / .46f), size);
            Copy(now, then);
            var is_ = Vector3.Normalize(now[first + 1].At - now[first].At);
            // (anywhere; nearly there already; the other way round)
            var kind = run % 8;
            var way = kind == 0 ? Vector3.Normalize(is_ + Any() * Some(0, .004f)) : kind == 1 ? -is_ : Any();
            var weight = run % 5 == 0 ? 1 : Some(0, 1);
            aim.Invoke(fight, [body, Boxed(now), side == 0 ? "j_ude_a_l" : "j_ude_a_r", side == 0 ? "j_ude_b_l" : "j_ude_b_r", way * Some(.2f, 2), weight, new HashSet<int>()]);
            then.Rotate(first, then[first].At, Quaternion.Slerp(Quaternion.Identity, AimBefore.FromTo(is_, way), weight));
            var apart = Vector3.Distance(now[first + 2].At, then[first + 2].At) * 1000;
            if(kind == 0) hair = MathF.Max(hair, apart);
            // (right round there's no shortest way: where it ends is what counts, not by which side it went)
            else if(kind != 1) off = MathF.Max(off, apart);
            else if(weight == 1) off = MathF.Max(off, Vector3.Distance(Vector3.Normalize(now[first + 1].At - now[first].At), way) * 100);
        }
        Console.WriteLine($"     an aimed limb's end: off by {off:0.000} mm; where it was hardly turned at all before (under .26°), {hair:0.000} mm");
        Check("an aimed punch or kick goes where it went", off < .5f && hair < 3.5f, (off, hair));
    }

    private static int Main() {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run();
    }

    // (Dalamud's own dlls are only found from there on)
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run() {
        (me, pal) = (Headless.Someone("Testa Probe", 0, new(100, 5, 80)), Headless.Someone("Proba Secunda", 2, new(101, 5, 80)));
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone);
        Headless.Around(me, pal);
        h = Headless.Start();
        (handPoser, fight) = (h.Its("handPoser"), h.Its("fight"));

        Slaps("an arm that's bent", () => Some(.35f, .95f), true, (_, by) => by < .1f);
        Slaps("an arm that's bent, its owner breathing", () => Some(.35f, .95f), false, (_, by) => by < .1f);
        Slaps("an arm that's nearly straight", () => Some(.95f, .9999f), false, (_, by) => by < .1f);
        Hurt();
        Aims();
        Meetings();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
