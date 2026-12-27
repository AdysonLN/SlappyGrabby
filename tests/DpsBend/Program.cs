using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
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

// Where a spot is on somebody, where a shaft's bones land that's bent into it, what's learnt of what others do to them after us, and the
// test toy: on skeletons made up here, against bent.txt, which was written by the build from before all this left Plugin.
//   dotnet run            today's Debug build
//   dotnet run -- write   writes bent.txt anew: only for a new case, or where a number is meant to change
internal static unsafe partial class Program {
    private const float Near = 2e-5f;   // (m, and of a turn or a size: what working it out in another order may do)
    private static int failed;
    private static Headless h = null!;
    private static readonly List<(string What, float[] Numbers)> found = new();

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    // ---- skeletons

    private readonly record struct Bone(string Name, int Parent, Vector3 At, Quaternion Turn, float Scale = 1f);

    private static T* Zeroed<T>(int count = 1) where T : unmanaged {
        var size = (nuint)(sizeof(T) * count);
        var at = (T*)NativeMemory.AlignedAlloc(size, 16);
        NativeMemory.Clear(at, size);
        return at;
    }

    /// <summary>Somebody's skeleton: its bones where the game has them now, by the model - and at rest the same.</summary>
    private sealed class Skel {
        public readonly hkaPose* Pose = Zeroed<hkaPose>();
        public readonly Skeleton* Drawn = Zeroed<Skeleton>();
        public readonly Bone[] Bones;
        private readonly hkQsTransformf[] game;

        public Skel(params Bone[] bones) {
            Bones = bones;
            game = bones.Select(b => At(b.At, b.Turn, b.Scale)).ToArray();
            var skeleton = Zeroed<hkaSkeleton>();
            skeleton->Bones.Data = Zeroed<hkaBone>(bones.Length);
            skeleton->Bones.Length = bones.Length;
            skeleton->ReferencePose.Data = Zeroed<hkQsTransformf>(bones.Length);
            skeleton->ReferencePose.Length = bones.Length;
            skeleton->ParentIndices.Data = Zeroed<short>(bones.Length);
            skeleton->ParentIndices.Length = bones.Length;
            for(var i = 0; i < bones.Length; i++) {
                *(nint*)&skeleton->Bones.Data[i].Name = Text(bones[i].Name);
                skeleton->ParentIndices.Data[i] = (short)bones[i].Parent;
                var (at, turn) = (bones[i].At, bones[i].Turn);
                if(bones[i].Parent >= 0) {
                    var up = bones[bones[i].Parent];
                    var back = Quaternion.Inverse(up.Turn);
                    (at, turn) = (Vector3.Transform(at - up.At, back), Quaternion.Normalize(back * turn));
                }
                skeleton->ReferencePose.Data[i] = At(at, turn, 1);
            }
            Pose->Skeleton = skeleton;
            Pose->ModelPose.Data = Zeroed<hkQsTransformf>(bones.Length);
            Pose->ModelPose.Length = Pose->LocalPose.Length = bones.Length;
            Pose->ModelInSync = 1;
            var part = Zeroed<PartialSkeleton>();
            part->HavokPoses[0] = (ulong)Pose;
            Drawn->PartialSkeletons = part;
            Drawn->PartialSkeletonCount = 1;
            Stand(Vector3.Zero, Quaternion.Identity, 1);
            Animate();
        }

        /// <summary>The game poses it anew: nothing of ours left on it.</summary>
        public void Animate() => game.CopyTo(new Span<hkQsTransformf>(Pose->ModelPose.Data, game.Length));

        public void Stand(Vector3 at, Quaternion turn, float size) {
            Drawn->Transform.Position = at;
            Drawn->Transform.Rotation = turn;
            Drawn->Transform.Scale = new Vector3(size);
        }
        /// <summary>From how it stands: bent over, on the spot - what's at rest stays.</summary>
        public Skel Lean(int from, Quaternion by) {
            var round = Bones[from].At;
            for(var i = from; i < game.Length; i++) game[i] = At(round + Vector3.Transform(Bones[i].At - round, by), Quaternion.Normalize(by * Bones[i].Turn), Bones[i].Scale);
            Animate();
            return this;
        }
        public int Index(string name) => Array.FindIndex(Bones, b => b.Name == name);
        public ref hkQsTransformf this[int bone] => ref Pose->ModelPose.Data[bone];
    }

    private static hkQsTransformf At(Vector3 at, Quaternion turn, float scale) {
        hkQsTransformf t = default;
        (t.Translation.X, t.Translation.Y, t.Translation.Z) = (at.X, at.Y, at.Z);
        (t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
        (t.Scale.X, t.Scale.Y, t.Scale.Z) = (scale, scale, scale);
        return t;
    }

    private static readonly Dictionary<string, nint> texts = new();
    private static nint Text(string text) {
        if(texts.TryGetValue(text, out var at)) return at;
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        var to = Zeroed<byte>(bytes.Length);   // (the lowest bit's a flag)
        bytes.CopyTo(new Span<byte>(to, bytes.Length));
        return texts[text] = (nint)to;
    }

    private static Quaternion Round(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);

    /// <summary>A body: hips, back, neck and head as the game turns them, and a shaft of either kind on the hips, straight out ahead.</summary>
    /// <param name="soft">The erect one shrunk away, the other one worn.</param>
    private static Skel Body(bool soft = false, float curve = 4f, int joints = 6, bool withShaft = true) {
        var hips = Round(Vector3.UnitZ, -90);            // (x down, y to the left)
        var head = new Quaternion(.5f, .5f, .5f, .5f);   // (x up, y ahead)
        var all = new List<Bone> {
            new("n_root", -1, default, Quaternion.Identity), new("j_kosi", 0, new(0, .95f, 0), hips), new("j_sebo_a", 1, new(0, 1.0f, 0), hips),
            new("j_sebo_b", 2, new(0, 1.12f, -.005f), hips), new("j_sebo_c", 3, new(0, 1.3f, -.01f), hips), new("j_kubi", 4, new(0, 1.5f, -.01f), hips), new("j_kao", 5, new(0, 1.58f, .01f), head),
        };
        if(!withShaft) return new Skel(all.ToArray());
        void Shaft(string name, int many, float step, float scale) {
            var (at, turn, up) = (new Vector3(0, .9f, .1f), Quaternion.Identity, 1);
            for(var i = 0; i < many; i++) {
                all.Add(new($"{name}{(char)('a' + i)}", up, at, turn, scale));
                up = all.Count - 1;
                turn = Quaternion.Normalize(Round(Vector3.UnitX, -curve) * turn);
                at += Vector3.Transform(Vector3.UnitZ * step, turn);
            }
        }
        Shaft("iv_ochinko_", joints, .03f, soft ? .0001f : 1f);
        Shaft("iv_funyachin_phy_", 4, .025f, 1f);
        // (something else that hangs off the third joint, and off that)
        var third = all.FindIndex(b => b.Name == "iv_ochinko_c");
        all.Add(new("iv_side", third, all[third].At + new Vector3(.02f, .01f, 0), Round(Vector3.UnitY, 30)));
        all.Add(new("iv_side_end", all.Count - 1, all[third].At + new Vector3(.05f, .01f, 0), Round(Vector3.UnitY, 60)));
        return new Skel(all.ToArray());
    }
    private static string[] Shaft(bool soft) => soft ? ["iv_funyachin_phy_a", "iv_funyachin_phy_b", "iv_funyachin_phy_c", "iv_funyachin_phy_d"]
        : ["iv_ochinko_a", "iv_ochinko_b", "iv_ochinko_c", "iv_ochinko_d", "iv_ochinko_e", "iv_ochinko_f", "iv_side", "iv_side_end"];

    [UnmanagedCallersOnly] private static hkQsTransformf* ModelBone(hkaPose* pose, int bone, int propagate) => pose->ModelPose.Data + bone;
    [UnmanagedCallersOnly] private static uint IsCharacter(nint one) => (uint)SceneObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static uint IsHuman(nint one) => (uint)CharacterBase.ModelType.Human;

    private static void Draw(nint who, Skel as_) {
        var draw = (CharacterBase*)Zeroed<FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human>();   // (its race and body type are looked at)
        var table = (SceneObject.ObjectVirtualTable*)Zeroed<CharacterBase.CharacterBaseVirtualTable>();
        *(nint*)&table->GetObjectType = (nint)(delegate* unmanaged<nint, uint>)&IsCharacter;
        *(nint*)&((CharacterBase.CharacterBaseVirtualTable*)table)->GetModelType = (nint)(delegate* unmanaged<nint, uint>)&IsHuman;
        ((SceneObject*)draw)->VirtualTable = table;
        draw->Skeleton = as_.Drawn;
        ((GameObject*)who)->DrawObject = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)draw;
    }

    // ---- the plugin

    private static IPlayerCharacter me = null!, pal = null!, toy = null!;
    private static nint Me => me.Address;
    private static nint Pal => pal.Address;

    private static Type Of(string type) => Headless.Dll.GetType("GrabbySlappy." + type, true)!;
    private static int frame = 1000;
    private static void NextFrame() {
        Of("Presence").GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
        h["renderFrame"] = ++frame;
        h["lastDt"] = .05f;
    }

    private static object Hole(Vector3 at, Vector3 way, params (string, object?)[] more) => Headless.New("DpsHole", [("Set", true), ("At", at), ("Way", way), .. more]);
    /// <summary>One right in the middle, its way in too: what's put left and what's put right of it come out as mirror images.</summary>
    private static object Middle(params (string, object?)[] more) => Hole(new(.18f, 0, 0), new(-1, 0, 0), more);
    private static object Default(int which) => h.Call("DpsDefault", which)!;
    private static object Tits => h.Get("DpsTitsSpot")!;

    // (what a class of it keeps to itself)
    private static object Its(string one) => h.Get(one)!;
    private static object? In(object one, string field) => Headless.Field(one.GetType(), field)!.GetValue(one);
    private static object? Do(object one, string method, params object?[] args) => one.GetType().GetMethods(Headless.Any).Single(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(one, args);

    private static void Apply() => Do(Its("dpsBender"), "Apply");
    private static void Learn(nint who) => Do(In(Its("dpsBender"), "after")!, "Measure", who);
    private static IDictionary Metres => (IDictionary)In(Its("dpsBender"), "metresNow")!;
    private static float[] Spot(nint who, int which, object hole) {
        object?[] args = [who, which, hole, null, null, null, null, null, null];
        return (bool)h.Call("DpsHoleWorld|holeSpots.World", args)! ? args[3..].SelectMany(v => V((Vector3)v!)).ToArray() : [];
    }

    private static float[] V(Vector3 v) => [v.X, v.Y, v.Z];
    private static Vector3 T(in hkQsTransformf t) => new(t.Translation.X, t.Translation.Y, t.Translation.Z);
    private static float[] All(in hkQsTransformf t) {
        // (a turn and its negative are the same)
        var q = new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
        if(q.W < 0 || q.W == 0 && q.X < 0) q = -q;
        return [t.Translation.X, t.Translation.Y, t.Translation.Z, q.X, q.Y, q.Z, q.W, t.Scale.X, t.Scale.Y, t.Scale.Z];
    }

    private static readonly List<string> told = new();

    /// <summary>A plugin of its own, you and a pair drawn.</summary>
    private static void Scene(Skel mine, Skel theirs) {
        Headless.Around(me, pal, toy);
        h = Headless.Start();
        h["RpLoose"] = false;
        // (what goes wrong in it is only told, and it goes on)
        told.Clear();
        Headless.Answer("IPluginLog.Warning", args => { if(args.OfType<string>().FirstOrDefault() is { } line && line.Contains("[dps]")) told.Add(line); return null; });
        h["LoggingOn|loggingOn"] = true;
        Draw(Me, mine);
        Draw(Pal, theirs);
        NextFrame();
    }

    /// <summary>The pair's shaft into that spot of yours, its base this far from it, for so many frames: where its bones are then.</summary>
    private static Skel Bent(string what, int which, object hole, Vector3 off, Skel? theirs = null, Skel? mine = null, float size = 1, Quaternion? turn = null, Action<Skel, int>? after = null, int frames = 12, bool soft = false,
        Action? before = null, bool still = false) {
        mine ??= Body(withShaft: false);
        theirs ??= Body(soft);
        Scene(mine, theirs);
        before?.Invoke();
        mine.Stand(new(100, 5, 80), Round(Vector3.UnitY, 25), size);
        NextFrame();
        var at = Spot(Me, which, hole);
        var facing = turn ?? Round(Vector3.UnitY, 205);
        var root = theirs.Bones[theirs.Index(Shaft(soft)[0])].At;
        theirs.Stand(new Vector3(at[0], at[1], at[2]) + Vector3.Transform(off, Round(Vector3.UnitY, 25)) - Vector3.Transform(root * size, facing), facing, size);
        h.Going("Dps", "dpsNow", [new object[] { Pal, Me, which, hole }]);
        for(var i = 0; i < frames; i++) {
            NextFrame();
            if(!still || i == 0) theirs.Animate();
            h.Call("breastShape.BeginBends");
            Apply();
            if(after == null) continue;
            var left = Shaft(soft).Select(n => theirs[theirs.Index(n)]).ToArray();
            after(theirs, i);
            Learn(Pal);
            if(i < frames - 1) continue;
            found.Add(($"{what}: as drawn, the last joint", All(theirs[theirs.Index(Shaft(soft).Last(n => !n.Contains("side")))])));
            for(var k = 0; k < left.Length; k++) theirs[theirs.Index(Shaft(soft)[k])] = left[k];
        }
        Check($"{what}: nothing went wrong", told.Count == 0, told.FirstOrDefault());
        found.Add(($"{what}: the spot", at));
        foreach(var name in Shaft(soft)) if(theirs.Index(name) is >= 0 and var i) found.Add(($"{what}: {name}", All(theirs[i])));
        found.Add(($"{what}: how long, m", [Metres.Contains(Pal) ? (float)Metres[Pal]! : -1]));
        return theirs;
    }

    // ---- the test toy

    private static Skel ToyBones() {
        var all = new List<Bone> { new("n_root", -1, default, Quaternion.Identity) };
        for(var i = 0; i < 16; i++) all.Add(new($"j_leash_{i:00}", i == 0 ? 0 : i, new(0, .002f * i, .013f * i), Round(Vector3.UnitX, 5 * i)));
        return new Skel(all.ToArray());
    }

    private static object? ToyGet(string field) => In(Its("testToy"), field);
    private static void ToySet(string field, object? value) => Headless.Field(Its("testToy").GetType(), field)!.SetValue(Its("testToy"), value);
    private static void ToyApply() => Do(Its("testToy"), "Apply");
    private static int Working() => (int)Do(Its("testToy"), "get_Working")!;

    private static void Toy(string what, int into, double phase, Action? before = null, float size = 1, bool stands = true, Quaternion? lean = null) {
        var (mine, its) = (Body(withShaft: false), ToyBones());
        Scene(mine, Body());
        if(lean is { } by) mine.Lean(1, by);
        mine.Stand(new(100, 5, 80), Round(Vector3.UnitY, 25), size);
        (h["DpsOn"], h["DpsToyHole"]) = (true, into);
        ToySet("On", true);
        ToySet("phase", phase);
        before?.Invoke();
        if(stands) {
            Draw(toy.Address, its);
            var key = Activator.CreateInstance(typeof(ValueTuple<nint, nint>), Me, (nint)2)!;
            ((IDictionary)h.Get("standIns.ours")!)[key] = Headless.New("StandIns+StandIn", ("Index", 0), ("Address", toy.Address), ("Stage", 2), ("FileChecked", true));
        }
        NextFrame();
        its.Animate();
        ToyApply();
        for(var i = 1; i <= 8; i++) found.Add(($"{what}: {its.Bones[i].Name}", All(its[i])));
        found.Add(($"{what}: where it stands", V(its.Drawn->Transform.Position)));
        found.Add(($"{what}: in, shown, worked, how deep", [(int)ToyGet("into")!, (int)ToyGet("shown")!, Working(), (float)ToyGet("Deep")!]));
        found.Add(($"{what}: whose, whose hands hold it", [(nint)ToyGet("Actor")! == toy.Address ? 1 : 0, (nint)ToyGet("HandActor")! == toy.Address ? 1 : 0]));
        if(ToyGet("shaft") is { } shaft) found.Add(($"{what}: for the hands", ((Vector3[])Headless.Field(shaft.GetType(), "Points")!.GetValue(shaft)!).SelectMany(V).Append((float)Headless.Field(shaft.GetType(), "Radius")!.GetValue(shaft)!).ToArray()));
        Check($"{what}: no error", h.Errors.All(e => !e.Contains("[dps]")), string.Join(" / ", h.Errors));
    }

    // ----

    private static int Main(string[] args) {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(string[] args) {
        (me, pal, toy) = (Headless.Someone("Testa Probe", 0, new(100, 5, 80)), Headless.Someone("Proba Secunda", 2, new(101, 5, 80)), Headless.Someone("Toya", 4, new(100, 5, 80)));
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone);
        Headless.Asked(typeof(FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager), "Instance", (nint)Zeroed<nint>());   // (no camera: nobody's too far from it)

        // ---- where a spot is
        string[] spots = ["pussy", "butthole", "mouth"];
        foreach(var (name, lean, size) in new[] { ("standing", Quaternion.Identity, 1f), ("bent over, bigger", Round(Vector3.UnitX, 70), 1.25f) }) {
            var mine = Body(withShaft: false).Lean(1, lean);
            Scene(mine, Body());
            mine.Stand(new(100, 5, 80), Round(Vector3.UnitY, 25), size);
            NextFrame();
            for(var which = 0; which < 3; which++) found.Add(($"{name}: {spots[which]}", Spot(Me, which, Default(which))));
            found.Add(($"{name}: cleavage", Spot(Me, 5, Tits)));
            found.Add(($"{name}: one set by hand", Spot(Me, 0, Hole(new(.17f, .02f, .01f), new(-.9f, .1f, .2f), ("InOut", .01f), ("Tilt", 12f), ("Turn", -8f), ("StartBy", new Vector3(.004f, .01f, -.02f)), ("MidAlong", .4f),
                ("Mid", new Vector3(.01f, 0, .02f)), ("Inside", new Vector3(-.01f, .03f, .01f))))));
        }

        // ---- the bend
        Bent("straight up into it", 0, Middle(), new(0, -.1f, .005f), turn: Round(Vector3.UnitY, 25) * Round(Vector3.UnitX, -90));
        Bent("from in front", 0, Default(0), new(0, -.02f, .13f));
        Bent("from behind", 1, Default(1), new(.01f, -.03f, -.12f), turn: Round(Vector3.UnitY, 25));
        Bent("all the way in, pushed together past the point", 0, Default(0), new(0, -.01f, .02f));
        Bent("a short one, just reaching", 0, Default(0), new(0, -.05f, .2f), Body(joints: 4));
        Bent("too short, only turned toward it", 0, Default(0), new(0, -.05f, .3f));
        Bent("out of reach, left as it is", 0, Default(0), new(0, 0, .6f));
        Bent("a frame in, still easing", 0, Default(0), new(0, -.02f, .13f), frames: 2);
        Bent("the soft one", 0, Default(0), new(0, -.02f, .06f), soft: true);
        Bent("a mouth, thinner in it", 2, Default(2), new(0, -.01f, .09f));
        Bent("between breasts", 5, Tits, new(0, -.08f, .02f));
        {
            var runs = (IDictionary)Its("tits.titsRuns");
            runs[Me] = Headless.New("Tits+TitsRun", ("From", Pal), ("Weight", 1f));
            runs[Pal] = Headless.New("Tits+TitsRun", ("From", Me), ("Weight", 1f));
            var mine = 0;
            var theirs = 0;
            h.Call("tits.TitsComeLater", Me, (Action)(() => mine++));
            h.Call("tits.TitsComeLater", Pal, (Action)(() => theirs++));
            h.Call("tits.TitsComeLater", Me, (Action)(() => mine += 10));
            var due = (Dictionary<nint, (double At, Action Fire)>)Its("tits.titsComeDue");
            foreach(var who in due.Keys) due[who] = (0, due[who].Fire);
            h.Call("tits.UpdateTitsCome");
            h.Call("tits.UpdateTitsCome");
            Check("two building up together: each comes once, even with a second press", mine == 1 && theirs == 1);
        }
        Bent("bigger, and bent over", 1, Default(1), new(0, .02f, -.12f), mine: Body(withShaft: false).Lean(1, Round(Vector3.UnitX, 80)), size: 1.3f, turn: Round(Vector3.UnitY, 25));
        Bent("not posed again by the game", 0, Default(0), new(0, -.02f, .13f), still: true);
        Bent("with a knot", 0, Default(0), new(0, -.02f, .1f), before: () => {
            h.Put("actorSettings.gposeSettings");
            ((IDictionary)h.Get("remotes")!)["TESTAPAL22"] = Headless.New("RemotePlayer", ("Uid", "TESTAPAL22"), ("Owner", Pal), ("Knot", (true, 9f, 2f)));
        });
        // (others, after us: each joint moved and turned where it is - or stretched out from the one before)
        Bent("moved by others after us", 0, Default(0), new(0, -.02f, .13f), after: (s, _) => {
            foreach(var name in Shaft(false).Take(6)) {
                ref var b = ref s[s.Index(name)];
                var turn = new Quaternion(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W);
                b = At(T(b) + Vector3.Transform(new Vector3(.002f, .004f, 0), turn), Quaternion.Normalize(turn * Round(Vector3.UnitX, 6)), b.Scale.X * 1.2f);
            }
        }, frames: 40);
        Bent("stretched by others after us", 0, Default(0), new(0, -.02f, .13f), after: (s, _) => {
            var from = T(s[s.Index("iv_ochinko_a")]);
            foreach(var name in Shaft(false).Take(6)) { ref var b = ref s[s.Index(name)]; var at = from + (T(b) - from) * 1.35f; (b.Translation.X, b.Translation.Y, b.Translation.Z) = (at.X, at.Y, at.Z); }
        }, frames: 40);

        // ---- the same, seen in a mirror
        {
            var turn = Round(Vector3.UnitY, 25);
            Vector3[] Side(float x) {
                var s = Bent($"put {(x < 0 ? "right" : "left")} of it", 0, Middle(("Mid", new Vector3(x * .2f, 0, 0))), new(x, -.04f, .1f));
                var back = Quaternion.Inverse(turn) * Round(Vector3.UnitY, 205);
                return Shaft(false).Take(6).Select(n => Vector3.Transform(T(s[s.Index(n)]), back)).ToArray();
            }
            var (left, right) = (Side(.06f), Side(-.06f));
            var out_ = left.Zip(right, (l, r) => Vector3.Distance(l with { X = -l.X }, r)).Max();
            Check("left and right of the spot: mirror images of each other", out_ < 1e-4f && MathF.Abs(left[^1].X) > .005f, $"{out_} m, {left[^1]} {right[^1]}");
        }

        // ---- the toy
        foreach(var (name, which) in new[] { ("a pussy", 0), ("a butthole", 1), ("a mouth", 2) })
            foreach(var phase in new[] { .1, .45, .95 }) Toy($"the toy, {name}, {phase.ToString(CultureInfo.InvariantCulture)} of a stroke", which, phase);
        Toy("the toy, each in turn, the second", -1, 6.45);
        Toy("the toy, moved, turned and bigger, on a big one bent over", 0, .45, () => (h["DpsPropOffsets"], h["DpsToySize"]) = (Enumerable.Range(0, 24).Select(i => i % 6 < 3 ? .01f * (i % 6) : 4f * (i % 6 - 2)).ToArray(), 1.4f), 1.2f, lean: Round(Vector3.UnitX, 60));
        Toy("the toy in both hands", 5, .45);
        Toy("the toy in the left hand, tugged", 3, .45, () => { ToySet("tug", .03f); ToySet("bob", .2f); });
        Toy("the toy, no stand-in yet", 0, .45, () => { ToySet("HandActor", toy.Address); ToySet("shaft", Headless.New("PropShaft", ("Actor", toy.Address))); }, stands: false);
        Toy("the toy put away", 5, .45, () => { ToySet("On", false); ToySet("HandActor", toy.Address); ToySet("shaft", Headless.New("PropShaft", ("Actor", toy.Address))); });

        StrokeGrips();
        RoundedRoute();
        DrawnChain();
        ChestLevel();
        ChestGrip();

        // ---- against what it was
        var file = Path.Combine(Headless.Meta("Here"), "bent.txt");
        if(args is ["write"]) {
            File.WriteAllLines(file, found.Select(f => $"{f.What} | {string.Join(" ", f.Numbers.Select(n => ((double)n).ToString("0.0000000", CultureInfo.InvariantCulture)))}"));
            Console.WriteLine($"{found.Count} lines written");
            return failed == 0 ? 0 : 1;
        }
        var was = File.ReadAllLines(file).Select(l => l.Split(" | ")).ToDictionary(l => l[0], l => l[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray());
        foreach(var part in found.GroupBy(f => f.What.Split(": ")[0])) {
            var wrong = part.Where(f => !was.TryGetValue(f.What, out var old) || old.Length != f.Numbers.Length || old.Zip(f.Numbers).Any(n => !(MathF.Abs(n.First - n.Second) <= Near))).ToList();
            Check($"{part.Key}: as it was", wrong.Count == 0, wrong.Count == 0 ? null : $"{wrong.Count} of {part.Count()}, {wrong[0].What}: {string.Join(" ", wrong[0].Numbers)}, was {(was.TryGetValue(wrong[0].What, out var it) ? string.Join(" ", it) : "not written")}");
        }
        Check("nothing of it left out", was.Keys.All(k => found.Any(f => f.What == k)), string.Join(", ", was.Keys.Where(k => found.All(f => f.What != k)).Take(3)));
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} wrong");
        return failed == 0 ? 0 : 1;
    }
}
