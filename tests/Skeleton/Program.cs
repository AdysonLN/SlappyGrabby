using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;
using SceneObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;

namespace GrabbySlappy.Tests;

// What's found out about a skeleton belongs to that one: another one made at the same address, with as many bones, is looked at itself
// (source/Skeletons.cs). The built GrabbySlappy.dll, started outside the game (tests/Contracts/Headless.cs), on skeletons made up here.
//   dotnet run            today's Debug build
//   dotnet run -- write   mouths.txt and faces.txt anew (Mouths.cs, Faces.cs)
internal static unsafe partial class Program {
    private static int failed;
    private static Headless h = null!;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static void Case(string what, Func<(bool Ok, object? Saw)> right) {
        try { var (ok, saw) = right(); Check(what, ok, saw); } catch(Exception ex) { Check(what, false, (ex.InnerException ?? ex).ToString()); }
    }

    // ---- skeletons

    private readonly record struct Bone(string Name, int Parent, Vector3 At, Quaternion Turn);

    /// <summary>A place in memory with room for a skeleton, and a pose of it.</summary>
    private sealed class Place(int most) {
        public readonly hkaSkeleton* Skeleton = (hkaSkeleton*)NativeMemory.AllocZeroed((nuint)sizeof(hkaSkeleton));
        public readonly hkaPose* Pose = (hkaPose*)NativeMemory.AllocZeroed((nuint)sizeof(hkaPose));
        private readonly hkaBone* bones = (hkaBone*)NativeMemory.AllocZeroed((nuint)(sizeof(hkaBone) * most));
        private readonly hkQsTransformf* rest = (hkQsTransformf*)NativeMemory.AlignedAlloc((nuint)(sizeof(hkQsTransformf) * most), 16), model = (hkQsTransformf*)NativeMemory.AlignedAlloc((nuint)(sizeof(hkQsTransformf) * most), 16);
        private readonly short* parents = (short*)NativeMemory.AllocZeroed((nuint)(sizeof(short) * most));

        /// <summary>This skeleton is there from now on: all of it exactly where the last one was.</summary>
        public Place Make(params Bone[] all) {
            for(var i = 0; i < all.Length; i++) {
                *(nint*)&bones[i].Name = Text(all[i].Name);
                parents[i] = (short)all[i].Parent;
                rest[i] = model[i] = At(all[i].At, all[i].Turn);
            }
            Skeleton->Bones.Data = bones;
            Skeleton->Bones.Length = all.Length;
            Skeleton->ReferencePose.Data = rest;
            Skeleton->ReferencePose.Length = all.Length;
            Skeleton->ParentIndices.Data = parents;
            Skeleton->ParentIndices.Length = all.Length;
            Pose->ModelPose.Data = model;
            Pose->ModelPose.Length = Pose->LocalPose.Length = all.Length;
            Pose->Skeleton = Skeleton;
            Pose->ModelInSync = 1;
            return this;
        }
    }

    private static hkQsTransformf At(Vector3 at, Quaternion turn) {
        hkQsTransformf t = default;
        (t.Translation.X, t.Translation.Y, t.Translation.Z) = (at.X, at.Y, at.Z);
        (t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
        (t.Scale.X, t.Scale.Y, t.Scale.Z) = (1, 1, 1);
        return t;
    }

    private static readonly Dictionary<string, nint> texts = new();
    private static nint Text(string text) {
        if(texts.TryGetValue(text, out var at)) return at;
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        var to = (byte*)NativeMemory.AlignedAlloc((nuint)bytes.Length, 16);   // (the lowest bit's a flag)
        bytes.CopyTo(new Span<byte>(to, bytes.Length));
        return texts[text] = (nint)to;
    }

    private static Quaternion Round(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * MathF.PI / 180);
    private static Bone[] Chain(float high, float degrees, params string[] names) =>
        names.Select((name, i) => new Bone(name, i - 1, new Vector3(0, high, 0.01f * i), Round(degrees))).ToArray();

    // ---- the plugin

    private static Type Of(string type) => Headless.Dll.GetType("GrabbySlappy." + type, true)!;
    private static void Phase() => Of("Presence").GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
    private static object Rig(Place p) => Of("Skeletons").GetMethod("Of", Headless.Any, [Headless.Kind("PoseView")!])!.Invoke(null, [Headless.View(Ptr(p))])!;
    private static object? Call(string method, params object?[] args) => h.Call(method, args);
    private static object Ptr(Place p) => Pointer.Box(p.Pose, typeof(hkaPose*));
    private static bool Same(Quaternion a, Quaternion b) => MathF.Abs(Quaternion.Dot(a, b)) > 0.99999f;
    private static object Written() => Activator.CreateInstance(Of("WrittenOn`1").MakeGenericType(typeof(int)), true)!;
    private static int Kept(object on) => (int)on.GetType().GetProperty("Count", Headless.Any)!.GetValue(on)!;
    private static void Write(object on, Place p, int bone, int what) => on.GetType().GetMethod("set_Item", Headless.Any)!.Invoke(on, [Ptr(p), bone, what]);
    private static int? Read(object on, Place p, int bone) {
        object?[] args = [Ptr(p), bone, null];
        return (bool)on.GetType().GetMethod("TryGetValue", Headless.Any)!.Invoke(on, args)! ? (int)args[2]! : null;
    }
    private static object BodyOf() => Headless.New("Body");
    private delegate bool Finder(nint actor, string name, out hkaPose* pose, out int index);

    // ---- bones moved

    [UnmanagedCallersOnly] private static hkQsTransformf* ModelBone(hkaPose* pose, int bone, int propagate) => pose->ModelPose.Data + bone;
    [UnmanagedCallersOnly] private static nint ModelBones(hkaPose* pose) => (nint)(&pose->ModelPose);
    [UnmanagedCallersOnly] private static uint IsCharacter(nint one) => (uint)SceneObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static uint IsHuman(nint one) => (uint)CharacterBase.ModelType.Human;

    private static Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter Me => me ??= Headless.Someone("Testa Probe", 0, new(100, 5, 80));
    private static Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter? me;

    /// <summary>Somebody there and drawn: a body, and what's hung on one of its bones.</summary>
    private static nint Drawn(Place body, Place hung, short on, bool self = false) => Drawn(body, hung, on, out _, self);
    private static nint Drawn(Place body, Place hung, short on, out Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter one, bool self = false) {
        one = Headless.Someone("Testb Probe", 1, default);
        if(self) Headless.Around(one); else Headless.Around(Me, one);
        return Dressed(one.Address, body, hung, on);
    }
    private static nint Dressed(nint who, Place body, Place hung, short on) {
        var draw = (CharacterBase*)NativeMemory.AllocZeroed((nuint)sizeof(FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human));   // (a whole one: race and body are read past the end of a CharacterBase, and what lay there made a Lalafell of somebody now and then)
        var table = (SceneObject.ObjectVirtualTable*)NativeMemory.AllocZeroed((nuint)sizeof(CharacterBase.CharacterBaseVirtualTable));
        *(nint*)&table->GetObjectType = (nint)(delegate* unmanaged<nint, uint>)&IsCharacter;
        *(nint*)&((CharacterBase.CharacterBaseVirtualTable*)table)->GetModelType = (nint)(delegate* unmanaged<nint, uint>)&IsHuman;
        ((SceneObject*)draw)->VirtualTable = table;
        var parts = (PartialSkeleton*)NativeMemory.AllocZeroed((nuint)(sizeof(PartialSkeleton) * 2));
        parts[0].HavokPoses[0] = (ulong)body.Pose;
        parts[1].HavokPoses[0] = (ulong)hung.Pose;
        parts[1].ConnectedParentBoneIndex = on;
        draw->Skeleton = (Skeleton*)NativeMemory.AllocZeroed((nuint)sizeof(Skeleton));
        draw->Skeleton->PartialSkeletons = parts;
        draw->Skeleton->PartialSkeletonCount = 2;
        ((GameObject*)who)->DrawObject = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)draw;
        return who;
    }

    private sealed class FullAt(string part) : StreamWriter(Stream.Null) {
        public override void WriteLine(string? line) {
            if(line!.Contains($"\"{part}\":")) throw new IOException("disk full");
            base.WriteLine(line);
        }
    }

    private static hkQsTransformf[] Bones(Place p) => new Span<hkQsTransformf>(p.Pose->ModelPose.Data, p.Pose->ModelPose.Length).ToArray();
    private static bool AsWas(Place p, hkQsTransformf[] was) => MemoryMarshal.AsBytes<hkQsTransformf>(Bones(p)).SequenceEqual(MemoryMarshal.AsBytes<hkQsTransformf>(was));

    /// <summary>What's told in the log of a move that's no number.</summary>
    private static List<string> Told(Action what) {
        var told = new List<string>();
        Headless.Answer("IPluginLog.Warning", args => { if(args.OfType<string>().FirstOrDefault() is { } line && line.StartsWith("[bones]")) told.Add(line); return null; });
        h["LoggingOn|loggingOn"] = true;
        try { what(); } finally { h["LoggingOn|loggingOn"] = false; }
        return told;
    }

    private static hkQsTransformf StartOf(object body, int bone, hkQsTransformf now) => (hkQsTransformf)Call("StartOf", body, bone, now)!;
    private static bool SameTurn(hkQsTransformf a, hkQsTransformf b) =>
        Same(new Quaternion(a.Rotation.X, a.Rotation.Y, a.Rotation.Z, a.Rotation.W), new Quaternion(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W));
    /// <summary>Noted as written on a bone in this frame.</summary>
    private static void Note(object body, int bone, hkQsTransformf under, hkQsTransformf result, string where = "Last") {
        var written = Activator.CreateInstance(Of("Written"))!;
        foreach(var (name, value) in new (string, object)[] { ("Valid", true), ("Base", under), ("Result", result) }) Headless.Field(written.GetType(), name)!.SetValue(written, value);
        ((IDictionary)Headless.Field(body.GetType(), where)!.GetValue(body)!)[bone] = written;
    }
    private static void DrawnAs(object body, params hkQsTransformf[] bones) => Headless.Field(body.GetType(), "Drawn")!.SetValue(body, bones);

    private static int Main(string[] args) {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args is ["write"]);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(bool write) {
        Headless.Around(Me);
        h = Headless.Start();

        // ---- the same one, another one
        Case("asked again in the same phase and in the next: the same", () => {
            var p = new Place(8).Make(Chain(1, 10, "a", "b", "c"));
            Phase();
            var first = Rig(p);
            var again = Rig(p);
            Phase();
            return (first == again && first == Rig(p), null);
        });
        Case("another one at its place, with as many bones, seen in the next phase", () => {
            var p = new Place(8).Make(Chain(1, 10, "a", "b", "c"));
            Phase();
            var first = Rig(p);
            p.Make(Chain(1.2f, 10, "a", "b", "c"));
            Phase();
            return (first != Rig(p), null);
        });
        Case("...one that rests the same, its bones called otherwise", () => {
            var p = new Place(8).Make(Chain(1, 10, "a", "b", "c"));
            Phase();
            var first = Rig(p);
            p.Make(Chain(1, 10, "a", "c", "b"));
            Phase();
            return (first != Rig(p), null);
        });
        Case("...one with more bones, at once", () => {
            var p = new Place(8).Make(Chain(1, 10, "a", "b", "c"));
            Phase();
            var first = Rig(p);
            p.Make(Chain(1, 10, "a", "b", "c", "d"));
            return (first != Rig(p), null);
        });
        Case("one without a bone doesn't fail", () => (Rig(new Place(1).Make()) != null, null));
        Case("two hundred bones, the last one another: told", () => {
            var names = Enumerable.Range(0, 200).Select(i => $"b{i}").ToArray();
            var bones = Chain(0.01f, 1, names);
            var p = new Place(200).Make(bones);
            Phase();
            var first = Rig(p);
            bones[^1] = bones[^1] with { At = new(0, 0.02f, 0) };
            p.Make(bones);
            Phase();
            return (first != Rig(p), null);
        });

        // ---- what's kept
        Case("a body's bones by name: the new one's, and what was written on the old one's let go of", () => {
            var p = new Place(8).Make(Chain(1, 10, "n_root", "j_kosi", "j_kao"));
            Phase();
            var body = BodyOf();
            int Index(string name) => (int)Call("BoneIndex", body, Ptr(p), name)!;
            var was = Index("j_kao");
            var last = (IDictionary)Headless.Field(body.GetType(), "Last")!.GetValue(body)!;
            last[2] = Activator.CreateInstance(Of("Written"));
            var kept = Index("j_kosi") == 1 && last.Count == 1;
            p.Make(Chain(1, 10, "n_root", "j_kao", "j_kosi"));
            Phase();
            return (was == 2 && kept && Index("j_kao") == 1 && last.Count == 0, $"{was} {kept} {Index("j_kao")} {last.Count}");
        });
        Case("...and what's held of a part, by the old one's bones", () => {
            var p = new Place(8).Make(Chain(1, 10, "n_root", "j_kosi", "j_kao"));
            Phase();
            var body = BodyOf();
            Call("BoneNames", body, Ptr(p));
            var pins = (Array)Headless.Field(body.GetType(), "PinLocal")!.GetValue(body)!;
            pins.SetValue(Activator.CreateInstance(pins.GetType().GetElementType()!), 0);
            Phase();
            Call("BoneNames", body, Ptr(p));
            var kept = pins.GetValue(0) != null;
            p.Make(Chain(1, 10, "n_root", "j_kao", "j_kosi"));
            Phase();
            Call("BoneNames", body, Ptr(p));
            return (kept && pins.GetValue(0) == null, kept);
        });
        Case("how a bone rests: the new one's (hands-9)", () => {
            var p = new Place(8).Make(Chain(1, 10, "n_root", "j_te_l"));
            Phase();
            var was = (Quaternion)Call("RestTurn", Ptr(p), 1)!;
            p.Make(Chain(1, 40, "n_root", "j_te_l"));
            Phase();
            var now = (Quaternion)Call("RestTurn", Ptr(p), 1)!;
            return (Same(was, Round(20)) && Same(now, Round(80)) && (Quaternion)Call("RestTurn", Ptr(p), -1)! == Quaternion.Identity, $"{was} {now}");
        });
        Case("a face's bones by name, those kept and those that tell (intimate-7)", () => {
            var p = new Place(8).Make(Chain(1, 0, "j_kao", "j_f_eye_l", "j_f_hoho_l"));
            Phase();
            bool Eye(int i) => (bool)Call("KeepFaceBone", Ptr(p), i)!;
            bool Tells(int i) => ((bool[])Call("FaceTells", Ptr(p))!)[i];
            int Named(string name) => ((Dictionary<string, int>)Call("FaceBoneIndex", Ptr(p))!)[name];
            var was = Eye(1) && !Eye(2) && !Tells(1) && Tells(2) && Named("j_f_eye_l") == 1;
            p.Make(Chain(1, 0, "j_kao", "j_f_hoho_l", "j_f_eye_l"));
            Phase();
            return (was && !Eye(1) && Eye(2) && Tells(1) && !Tells(2) && Named("j_f_eye_l") == 2, was);
        });
        foreach(var part in new[] { "bones", "slots" }) Case($"face record: writing {part} failed, stopped once without counting the frame", () => {
            Drawn(new Place(2).Make(Chain(1, 0, "n_root", "j_kao")), new Place(2).Make(Chain(1, 0, "j_kao", "j_f_ago")), 1, self: true);
            Phase();
            using var writer = new FullAt(part);
            var recorder = h.Get("faceRecorder")!;
            var type = recorder.GetType();
            Headless.Set(recorder, "writer", writer);
            Headless.Set(recorder, "lastFrameAt", -1d);
            var said = new List<string>();
            Headless.Answer("IChatGui.Print", args => { said.Add(args[0]!.ToString()!); return null; });
            try { type.GetMethod("Frame", Headless.Any)!.Invoke(recorder, null); }
            finally { StandIn.Answers.TryRemove("IChatGui.Print", out _); }
            var frames = Headless.Field(type, "frames")!.GetValue(recorder);
            return (Headless.Field(type, "writer")!.GetValue(recorder) == null && frames is 0L && said.Count == 1 && said[0].Contains("writing failed - disk full"),
                $"{frames} frames, {string.Join(" / ", said)}");
        });
        Case("pose record: the hand taken after the command but before the first frame is in both halves", () => {
            var body = new Place(2).Make(Chain(1, 0, "n_root", "j_kao"));
            var who = Drawn(body, new Place(1).Make(Chain(1, 0, "j_f_ago")), 1);
            Phase();
            Of("PoseRecorder").GetMethod("Command", Headless.Any)!.Invoke(null, ["one", h.Get("scene"), h.Get("filesAhead"), h.Get("holds"), h.Get("dpsActors")]);
            var type = Of("PoseRecorder");
            var now = type.GetProperty("Now", Headless.Any)!;
            var recording = now.GetValue(null)!;
            var hands = (Array)h.Get(Headless.OwnHands)!;
            try {
                hands.SetValue(Headless.New("HandHold", ("Actor", who)), 0);
                type.GetMethod("Before", Headless.Any)!.Invoke(recording, null);
                body.Pose->ModelPose.Data[0].Translation.Y = 2;
                type.GetMethod("Drawn", Headless.Any)!.Invoke(recording, null);
                var file = Headless.Field(type, "file")!.GetValue(recording)!;
                var frames = (List<float[]>)Headless.Field(file.GetType(), "Frames")!.GetValue(file)!;
                var frame = frames.Single();
                // (one character, its root, two bones and the face, ten floats each way)
                return (frame.Length == 80 && frame[11] == 1 && frame[51] == 2, frame.Length);
            } finally { hands.SetValue(null, 0); now.SetValue(null, null); }
        });
        Case("what hangs off a bone", () => {
            var p = new Place(8).Make(new Bone("a", -1, default, Round(0)), new("b", 0, default, Round(0)), new("c", 1, default, Round(0)));
            Phase();
            var was = ((int[])Call("jiggles.JiggleBelow", Ptr(p), 1)!).Length;
            p.Make(new Bone("a", -1, default, Round(0)), new("b", 0, default, Round(0)), new("c", 0, default, Round(0)));
            Phase();
            return (was == 1 && ((int[])Call("jiggles.JiggleBelow", Ptr(p), 1)!).Length == 0, was);
        });
        Case("which way a shaft bone points", () => {
            Bone[] Shaft(Vector3 way) => Enumerable.Range(0, 6).Select(i => new Bone($"iv_ochinko_{(char)('a' + i)}", i - 1, way, Quaternion.Identity)).ToArray();
            var p = new Place(8).Make(Shaft(Vector3.UnitX));
            Phase();
            var was = (int)Call("SoftAlongAxis", BodyOf(), Ptr(p), 1)!;
            p.Make(Shaft(Vector3.UnitZ));
            Phase();
            var now = (int)Call("SoftAlongAxis", BodyOf(), Ptr(p), 1)!;
            return (was == 0 && now == 2, $"{was} {now}");
        });
        Case("a stand-in's bones by number", () => {
            var p = new Place(8).Make(Chain(1, 0, "n_root", "j_leash_00", "j_leash_01"));
            Phase();
            var was = (int)Call("LeashBoneN", Ptr(p), 1)!;
            p.Make(Chain(1, 0, "n_root", "j_leash_01", "j_leash_00"));
            Phase();
            return (was == 2 && (int)Call("LeashBoneN", Ptr(p), 1)! == 1 && (int)Call("LeashBoneN", Ptr(p), 300)! == -1, was);
        });

        Case("a stand-in's bone at rest: on top of its parents', the new one's, and nothing made for it again (P3)", () => {
            var p = new Place(8).Make(new Bone("a", -1, Vector3.UnitY, Round(90)), new("b", 0, Vector3.UnitX, Round(0)));
            Phase();
            Vector3 Rest() => (((Vector3 At, Quaternion Turn))Call("DpsPropRest", Ptr(p), 1)!).At;
            var was = Rest();
            var kept = Headless.Field(Of("Rig"), "PropRests")!;
            var list = kept.GetValue(Rig(p));
            Phase();
            var again = Rest() == was && kept.GetValue(Rig(p)) == list;
            p.Make(new Bone("a", -1, Vector3.UnitY, Round(0)), new("b", 0, Vector3.UnitX, Round(0)));
            Phase();
            return (Vector3.Distance(was, new(0, 2, 0)) < 1e-5f && again && Vector3.Distance(Rest(), new(1, 1, 0)) < 1e-5f, $"{was} {again} {Rest()}");
        });

        Case("all of a skeleton at rest, for the skins: worked out once, the new one's when it's another", () => {
            var p = new Place(8).Make(new Bone("a", -1, Vector3.UnitY, Round(90)), new("b", 0, Vector3.UnitX, Round(0)));
            Phase();
            string Rest() => string.Join(" ", ((IEnumerable)Of("Rig").GetProperty("Rest", Headless.Any)!.GetValue(Rig(p))!).Cast<object>().Select(b => {
                var at = (((Vector3 At, Quaternion Turn, Vector3 Scale))b.GetType().GetProperty("Model", Headless.Any)!.GetValue(b)!).At;
                return $"{b.GetType().GetProperty("Name", Headless.Any)!.GetValue(b)}<{b.GetType().GetProperty("Parent", Headless.Any)!.GetValue(b)} {MathF.Round(at.X)},{MathF.Round(at.Y)}";
            }));
            object All() => Of("Rig").GetProperty("Rest", Headless.Any)!.GetValue(Rig(p))!;
            var (was, list) = (Rest(), All());
            Phase();
            var again = All() == list;
            p.Make(new Bone("a", -1, Vector3.UnitY, Round(0)), new("b", 0, Vector3.UnitX, Round(0)));
            Phase();
            return (was == "a<-1 0,1 b<0 0,2" && again && Rest() == "a<-1 0,1 b<0 1,1", $"{was} | {again} | {Rest()}");
        });
        Case("the bones of the other skeletons, hung on the body's at rest", () => {
            var body = new Place(8).Make(new Bone("a", -1, Vector3.UnitY, Round(90)), new("head", 0, Vector3.UnitX, Round(0)));
            var hung = new Place(8).Make(new Bone("head", -1, new(9, 9, 9), Round(0)), new("ear", 0, Vector3.UnitX, Round(0)), new("tip", 1, Vector3.UnitX, Round(0)));
            var who = Drawn(body, hung, 1);
            Phase();
            var rest = new Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)> { ["head"] = (new(0, 2, 0), Round(90), Vector3.One) };
            var parents = new Dictionary<string, string>();
            Call("AddOtherSkeletons", who, rest, parents);
            return (rest.Count == 3 && Vector3.Distance(rest["ear"].At, new(0, 3, 0)) < 1e-5f && Vector3.Distance(rest["tip"].At, new(0, 4, 0)) < 1e-5f &&
                parents["ear"] == "head" && parents["tip"] == "ear" && rest["head"].At.Y == 2, string.Join(" ", rest.Select(r => $"{r.Key} {r.Value.At}")));
        });
        Case("a bone by name in what's hung on them: found, and again from what's kept; none of that name isn't looked for each time", () => {
            var who = Drawn(new Place(8).Make(Chain(1, 0, "a", "b")), new Place(8).Make(Chain(1, 0, "h", "ear")), 1);
            Phase();
            var find = Of("Skeletons").GetMethod("CachedAnyBone", Headless.Any)!.CreateDelegate<Finder>();
            int Found(string name) => find(who, name, out _, out var index) ? index : -1;
            var found = $"{Found("ear")} {Found("ear")} {Found("b")} {Found("tail")}";
            return (found == "1 1 1 -1" && ((IDictionary)h.Get("anyBoneMissing")!).Contains((who, "tail")), found);
        });
        Case("the point at a wrist: the nearest to the joint at rest, found once and kept on the skin itself; none without the joint", () => {
            var skin = Headless.New("SkinCloud");
            var points = (IList)Headless.Field(skin.GetType(), "Vertices")!.GetValue(skin)!;
            foreach(var x in new[] { 3f, 1f, 2f }) points.Add(Headless.New("SkinVertex", ("Rest", new Vector3(x, 0, 0))));
            ((Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)>)Headless.Field(skin.GetType(), "Rest")!.GetValue(skin)!)["j_te_l"] = (Vector3.Zero, Quaternion.Identity, Vector3.One);
            int Wrist(int side) => (int)Call("WristSkin", skin, side)!;
            var found = $"{Wrist(0)} {Wrist(1)}";
            points.Clear();
            found += $" {Wrist(0)} {Wrist(1)}";
            return (found == "1 -1 1 -1" && (int)Call("WristSkin", Headless.New("SkinCloud"), 0)! == -1, found);
        });
        Case("flipping the palms measures the other face of both hands on the same skin", () => {
            var skin = Headless.New("SkinCloud", ("Done", true));
            var rest = (IDictionary)Headless.Field(skin.GetType(), "Rest")!.GetValue(skin)!;
            var hands = (IList[])Headless.Field(skin.GetType(), "Hand")!.GetValue(skin)!;
            void Joint(string name, Vector3 point) => rest[name] = (point, Quaternion.Identity, Vector3.One);
            // With the same joints on both sides, the two palms face opposite ways.
            for(var side = 0; side < 2; side++) {
                var s = side == 0 ? "l" : "r";
                Joint($"j_te_{s}", default);
                Joint($"j_naka_a_{s}", new(.1f, 0, 0));
                Joint($"j_hito_a_{s}", new(.1f, .02f, 0));
                Joint($"j_ko_a_{s}", new(.1f, -.02f, 0));
                foreach(var z in new[] { .01f, -.02f })
                    for(var i = 0; i < 5; i++)
                        hands[side].Add(Headless.New("HandPoint", ("Top", $"j_te_{s}"), ("Rest", new Vector3(.05f + i * .005f, 0, z))));
            }
            (float, float) Depths(bool flipped) {
                h.Setting("FlipPalm", flipped);
                return ((float)Call("PalmDepth", Me.Address, 0)!, (float)Call("PalmDepth", Me.Address, 1)!);
            }
            var skins = (IDictionary)h.Get("skins.there")!;
            skins[Me.Address] = skin;
            try {
                var found = (Depths(false), Depths(true), Depths(false));
                return (found == ((.01f, .02f), (.02f, .01f), (.01f, .02f)), found);
            } finally { skins.Remove(Me.Address); h.Setting("FlipPalm", false); }
        });
        Case("what was written on a pose: there till another skeleton's is at its place (core-25)", () => {
            var p = new Place(8).Make(Chain(1, 0, "a", "b"));
            Phase();
            var on = Written();
            Write(on, p, 1, 7);
            Phase();
            var was = Read(on, p, 1) == 7 && Read(on, p, 0) == null;
            p.Make(Chain(2, 0, "a", "b"));
            Phase();
            return (was && Read(on, p, 1) == null && Kept(on) == 0, was);
        });
        Case("...taken off again", () => {
            var p = new Place(8).Make(Chain(1, 0, "a", "b"));
            Phase();
            var on = Written();
            Write(on, p, 1, 7);
            object?[] args = [Ptr(p), 1, null];
            var gone = (bool)on.GetType().GetMethod("Remove", Headless.Any)!.Invoke(on, args)!;
            return (gone && (int)args[2]! == 7 && Read(on, p, 1) == null, null);
        });
        Case("...on more poses than there's room for: the ones written on lately stay", () => {
            var on = Written();
            var all = Enumerable.Range(0, 400).Select(i => new Place(1).Make(Chain(1, 0, "x"))).ToArray();
            for(var i = 0; i < all.Length; i++) { if(i % 10 == 0) { Phase(); Write(on, all[0], 0, 1); } Write(on, all[i], 0, i + 1); }
            return (Kept(on) is > 150 and <= 256 && Read(on, all[^1], 0) == 400 && Read(on, all[0], 0) == 1 && Read(on, all[1], 0) == null, Kept(on));
        });

        // ---- moved
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone);
        var nan = new Vector3(0, float.NaN, 0);
        Case("a bone turned or moved by what isn't a number: nothing's changed, told once for each who asks (hands-24)", () => {
            var p = new Place(8).Make(Chain(1, 10, "a", "b", "c"));
            Phase();
            var (body, was, touched) = (BodyOf(), Bones(p), new HashSet<int>());
            var told = Told(() => {
                for(var i = 0; i < 2; i++) {
                    Call("RotateSubtree", body, Ptr(p), 1, nan, Round(30), touched, "Elbow");
                    Call("RotateSubtree", body, Ptr(p), 1, Vector3.Zero, new Quaternion(0, 0, float.PositiveInfinity, 1), touched, "Wrist");
                    Call("RotateSubtree", body, Ptr(p), 1, Vector3.Zero, default(Quaternion), touched, "Wrist");
                    Call("MoveSubtree", body, Ptr(p), 1, nan, touched, "Hips");
                }
            });
            var kept = AsWas(p, was) && touched.Count == 0;
            Call("MoveSubtree", body, Ptr(p), 1, Vector3.UnitX, touched, "Hips");
            var now = Bones(p);
            return (kept && told.Count == 3 && told.Count(l => l.Contains("Elbow")) == 1 && told.Count(l => l.Contains("Hips")) == 1
                && now[0].Translation.X == 0 && now[1].Translation.X == 1 && now[2].Translation.X == 1, $"{kept} {string.Join(" / ", told)}");
        });
        Case("what's hung on a bone: moved with it, a second time in the frame only by what the bone has moved since", () => {
            var (p, hat) = (new Place(8).Make(Chain(1, 0, "a", "b")), new Place(8).Make(Chain(2, 0, "h", "i")));
            var who = Drawn(p, hat, 1);
            Phase();
            h["renderFrame"] = 10;
            var before = new Dictionary<int, hkQsTransformf> { [1] = p.Pose->ModelPose[1] };
            p.Pose->ModelPose.Data[1].Translation.X = 1;
            Call("MoveHungSkeletons", who, Ptr(p), before, "Kiss");
            var once = hat.Pose->ModelPose[0].Translation.X;
            p.Pose->ModelPose.Data[1].Translation.X = 1.5f;
            Call("MoveHungSkeletons", who, Ptr(p), before, "Legs");
            var twice = Bones(hat);
            // (the next frame, the game hasn't posed it again: from where it was before all that)
            h["renderFrame"] = 11;
            p.Pose->ModelPose.Data[1].Translation.X = 1;
            Call("MoveHungSkeletons", who, Ptr(p), before, "Kiss");
            var next = hat.Pose->ModelPose[0].Translation.X;
            return (once == 1 && twice[0].Translation.X == 1.5f && twice[1].Translation.X == 1.5f && next == 1, $"{once} {twice[0].Translation.X} {twice[1].Translation.X} {next}");
        });
        Case("...the bone gone wrong: none of it is moved, and the next move goes from where it was left", () => {
            var (p, hat) = (new Place(8).Make(Chain(1, 0, "a", "b")), new Place(8).Make(Chain(2, 0, "h", "i")));
            var who = Drawn(p, hat, 1);
            Phase();
            h["renderFrame"] = 20;
            var before = new Dictionary<int, hkQsTransformf> { [1] = p.Pose->ModelPose[1] };
            p.Pose->ModelPose.Data[1].Translation.X = 1;
            Call("MoveHungSkeletons", who, Ptr(p), before, "Kiss");
            var was = Bones(hat);
            var told = Told(() => {
                p.Pose->ModelPose.Data[1].Rotation.W = float.NaN;
                Call("MoveHungSkeletons", who, Ptr(p), before, "Fight");
                (p.Pose->ModelPose.Data[1].Rotation.W, p.Pose->ModelPose.Data[1].Translation.X) = (0, 3);   // (no turn at all)
                Call("MoveHungSkeletons", who, Ptr(p), before, "Fight");
            });
            var kept = AsWas(hat, was);
            (p.Pose->ModelPose.Data[1].Rotation.W, p.Pose->ModelPose.Data[1].Translation.X) = (1, 2);
            Call("MoveHungSkeletons", who, Ptr(p), before, "Fight");
            return (kept && told.Count == 1 && hat.Pose->ModelPose[0].Translation.X == 2, $"{kept} {string.Join(" / ", told)} {hat.Pose->ModelPose[0].Translation.X}");
        });

        Case("followed: twice is once, there till the next bone update begins, and known in that one as the last's (hands-13)", () => {
            HashSet<nint> Now() => (HashSet<nint>)Of("Skeletons").GetProperty("Followed", Headless.Any)!.GetValue(null)!;
            HashSet<nint> Last() => (HashSet<nint>)Of("Skeletons").GetProperty("FollowedLast", Headless.Any)!.GetValue(null)!;
            Call("BoneUpdate");
            var frame = (int)h.Get("renderFrame")!;
            Call("Follow", (nint)0x1000);
            Call("Follow", (nint)0x2000);
            Call("Follow", (nint)0x1000);
            var twice = Now().Count == 2 && (bool)Call("Follows", (nint)0x1000)! && !Last().Contains(0x1000);
            Call("BoneUpdate");
            var next = Now().Count == 0 && Last().SetEquals([0x1000, 0x2000]) && (int)h.Get("renderFrame")! == frame + 1;
            Call("Follow", (nint)0x1000);
            Call("Unfollow", (nint)0x1000);
            var gone = Now().Count == 0 && Last().SetEquals([0x2000]);
            Call("BoneUpdate");
            return (twice && next && gone && Now().Count == 0 && Last().Count == 0, $"{twice} {next} {gone}");
        });
        Case("a body nothing pulls is kept while it's followed: known by the last bone update's, as nobody's said yet in this one", () => {
            Headless.Around(Headless.Someone("Testa Probe", 0, default));
            var there = ((System.Collections.IEnumerable)h.Get("Objects")!).Cast<Dalamud.Game.ClientState.Objects.Types.IGameObject>().First().Address;
            h.Put("bodies", there, Headless.New("Body", ("Actor", there)));
            var bodies = (IDictionary)h.Get("bodies")!;
            Call("BoneUpdate");
            Call("Follow", there);
            Call("BoneUpdate");
            Call("springs.Step");
            var kept = bodies.Contains(there);
            Call("BoneUpdate");
            Call("springs.Step");
            return (kept && !bodies.Contains(there), kept);
        });

        // ---- where a skin is now (source/SkinNow.cs). Its bones rest at 0, so a point on one is where the bone is
        Headless.Asked(typeof(hkaPose), "GetSyncedPoseModelSpace", (nint)(delegate* unmanaged<hkaPose*, nint>)&ModelBones);
        ChainConstraints();
        var at = Vector3.Zero;
        (nint Who, Place Body, Place Hung, object Skin) Skinned() {
            var (p, hung) = (new Place(8).Make(new("j_kosi", -1, at, Quaternion.Identity), new("j_te_l", 0, at, Quaternion.Identity)),
                new Place(8).Make(new("j_kao", -1, at, Quaternion.Identity), new("n_ear_a_l", 0, at, Quaternion.Identity)));
            var who = Drawn(p, hung, 0);
            Phase();
            Call("BoneUpdate");
            h["inBoneUpdate"] = true;
            return (who, p, hung, Skin());
        }
        object Skin() {
            var names = new[] { "j_kosi", "j_te_l", "n_ear_a_l" };
            var skin = Headless.New("SkinCloud", ("BoneNames", names.ToList()));
            foreach(var name in names) ((Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)>)Headless.Field(skin.GetType(), "Rest")!.GetValue(skin)!)[name] = (Vector3.Zero, Quaternion.Identity, Vector3.One);
            return skin;
        }
        object? OfSkin(string method, params object?[] args) => In("skinNow", method, args);
        object? In(string whose, string method, params object?[] args) => Of("SkinNow").GetMethods(Headless.Any).Single(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(h.Get(whose), args);
        float PointOn(nint who, Place p, object skin, int slot, string whose = "skinNow") {
            var point = Headless.New("SkinVertex", ("Bones", new[] { slot }), ("Weights", new[] { 1f }), ("RestNormal", Vector3.UnitZ));
            object?[] args = [Call("BodyFor", who), Headless.View(Ptr(p)), skin, point, null, null];
            return (bool)In(whose, "SkinPointNow", args)! ? ((Vector3)args[4]!).X : float.NaN;
        }
        void MoveTo(Place p, float x) { for(var i = 0; i < p.Pose->ModelPose.Length; i++) p.Pose->ModelPose.Data[i].Translation.X = x; }
        Case("a skin's place: read once a frame - posed since, it's where it was till that's said (Forget), and then where it is, in the same frame", () => {
            var (who, p, _, skin) = Skinned();
            MoveTo(p, 1);
            var first = PointOn(who, p, skin, 0);
            MoveTo(p, 2);
            var unsaid = PointOn(who, p, skin, 0);
            OfSkin("Forget", who);
            var said = PointOn(who, p, skin, 0);
            MoveTo(p, 3);
            Call("BoneUpdate");
            var next = PointOn(who, p, skin, 0);
            return ((first, unsaid, said, next) == (1, 1, 2, 3), $"{first} {unsaid} {said} {next}");
        });
        Case("...a hand still on the skin they had before they changed: that one too, and neither takes the other's place", () => {
            var (who, p, _, skin) = Skinned();
            var had = Skin();
            MoveTo(p, 1);
            var first = (PointOn(who, p, skin, 0), PointOn(who, p, had, 0));
            MoveTo(p, 2);
            var unsaid = (PointOn(who, p, skin, 0), PointOn(who, p, had, 0));
            OfSkin("Forget", who);
            var said = (PointOn(who, p, skin, 0), PointOn(who, p, had, 0));
            return (first == (1, 1) && unsaid == (1, 1) && said == (2, 2), $"{first} {unsaid} {said}");
        });
        Case("...only an arm of theirs", () => {
            var (who, p, _, skin) = Skinned();
            MoveTo(p, 1);
            _ = (PointOn(who, p, skin, 0), PointOn(who, p, skin, 1));
            MoveTo(p, 2);
            OfSkin("Forget", who, 1);
            var other = (PointOn(who, p, skin, 0), PointOn(who, p, skin, 1));
            OfSkin("Forget", who, 0);
            var said = (PointOn(who, p, skin, 0), PointOn(who, p, skin, 1));
            return (other == (1, 1) && said == (1, 2), $"{other} {said}");
        });
        Case("...what the ghost of a hand reads is its own: the hands' stays as it was known, or not known", () => {
            var (who, p, _, skin) = Skinned();
            MoveTo(p, 1);
            _ = PointOn(who, p, skin, 0);
            MoveTo(p, 2);
            var ghosts = (PointOn(who, p, skin, 0, "ghostSkin"), PointOn(who, p, skin, 1, "ghostSkin"));
            MoveTo(p, 3);
            var hands = (PointOn(who, p, skin, 0), PointOn(who, p, skin, 1));
            return (ghosts == (2, 2) && hands == (1, 3), $"{ghosts} {hands}");
        });
        Case("...posed by a kiss: as drawn last frame. A climax on top of it: as they are", () => {
            var (who, p, _, skin) = Skinned();
            MoveTo(p, 1);
            var body = Call("BodyFor", who)!;
            DrawnAs(body, At(new(7, 0, 0), Quaternion.Identity), At(new(7, 0, 0), Quaternion.Identity));
            var frame = (int)h.Get("renderFrame")!;
            Headless.Set(body, "KissPosedFrame", frame);
            var kissed = PointOn(who, p, skin, 0);
            Headless.Set(body, "ClimaxPosedFrame", frame);
            OfSkin("Forget", who);
            var after = PointOn(who, p, skin, 0);
            return ((kissed, after) == (7, 1), $"{kissed} {after}");
        });
        Case("...crouched: the hair's and the ears' bones go with the head for whoever asks off the bone update, and only for them", () => {
            var (who, p, hung, skin) = Skinned();
            MoveTo(p, 1);
            MoveTo(hung, 1);
            var (stood, down) = (At(default, Quaternion.Identity), At(new(5, 0, 0), Quaternion.Identity));
            var shifts = (IDictionary)Headless.Field(Of("Crouching"), "shifts")!.GetValue(h.Get("crouching"))!;
            shifts[who] = Headless.Fit(new object[] { h.Get("renderFrame")!, new[] { stood, stood, stood }, new[] { down, stood, stood } }, shifts.GetType().GetGenericArguments()[1]);
            var there = (PointOn(who, p, skin, 0), PointOn(who, p, skin, 2));
            h["inBoneUpdate"] = false;
            var shown = (PointOn(who, p, skin, 0), PointOn(who, p, skin, 2));
            shifts.Clear();
            return (there == (1, 1) && shown == (1, 6), $"{there} {shown}");
        });
        Case("what Customize+ does after us: how they're drawn against how we left them, put on the skin the frame after - not measured on a record from longer ago", () => {
            var (who, p, _, skin) = Skinned();
            MoveTo(p, 1);
            Call("RecordPre", who);
            MoveTo(p, 1.5f);
            Call("UpdateDelta", who);
            Call("BoneUpdate");
            MoveTo(p, 2);
            var measured = PointOn(who, p, skin, 0);
            Call("BoneUpdate");
            MoveTo(p, 4);
            Call("UpdateDelta", who);
            var old = PointOn(who, p, skin, 0);
            h["inBoneUpdate"] = false;
            return ((measured, old) == (2.5f, 4.5f), $"{measured} {old}");
        });
        // (another race's, with as many bones, exactly where theirs was: made anew between our bone update and how it's drawn)
        Bone[] another = [new("j_kosi", -1, Vector3.One, Round(30)), new("j_te_l", 0, Vector3.One, Round(30))];
        Case("...made anew at the same place since: the new one isn't measured against the old one's bones", () => {
            bool Measured(bool anew) {
                var (who, p, _, _) = Skinned();
                MoveTo(p, 1);
                Call("RecordPre", who);
                if(anew) p.Make(another);
                Phase();
                MoveTo(p, 1.5f);
                Call("UpdateDelta", who);
                h["inBoneUpdate"] = false;
                return Headless.Field(Of("Body"), "Delta")!.GetValue(Call("BodyFor", who)) != null;
            }
            var (same, other) = (Measured(false), Measured(true));
            return (same && !other, $"{same} {other}");
        });
        Case("...the head for the props too", () => {
            bool Known(bool anew) {
                var (who, p, _, _) = Skinned();
                Call("propHands.RpHeadIs", who, Ptr(p), 1);
                if(anew) p.Make(another);
                Phase();
                MoveTo(p, 1.5f);
                Call("propHands.RecordRpHeads");
                h["inBoneUpdate"] = false;
                return ((IDictionary)h.Get("propHands.rpHeadDrawn")!).Contains(who);
            }
            var (same, other) = (Known(false), Known(true));
            return (same && !other, $"{same} {other}");
        });
        // (Customize+: a chest raised and a neck squeezed, both carried on to the bones above - which are the body's own. The face is another skeleton: it stays)
        foreach(var (what, face, body, wants) in new[] {
            ("a chest and neck changed under a face that stays: the mouth stays with the face", 0f, .01f, 0f),
            ("the head itself moved, both of them: the mouth goes along", .02f, .02f, .02f), ("a face moved alone: with it", .015f, 0f, .015f) })
            Case($"the head for the props, {what}", () => {
                Bone[] chest = Chain(1, 0, "j_sebo_c", "j_kao"), skull = Chain(1, 0, "j_kao", "j_f_ago");
                var (p, its) = (new Place(2).Make(chest), new Place(2).Make(skull));
                var who = Drawn(p, its, 1);
                static void Up(Place at, int bone, float by, float wide = 1) { ref var b = ref at.Pose->ModelPose.Data[bone]; b.Translation.Y += by; b.Scale.X *= wide; }
                Phase();
                h["inBoneUpdate"] = true;
                Call("BoneUpdate");
                Call("propHands.RpHeadIs", who, Ptr(p), 1);
                Up(p, 1, body, .76f);
                Up(its, 0, face);
                Up(its, 1, face);
                Call("propHands.RecordRpHeads");
                (p, its) = (p.Make(chest), its.Make(skull));   // (the next frame, as the game poses them)
                var shift = (Matrix4x4?)Call("propHands.RpHeadShiftNow", who, Ptr(p), 1);
                h["inBoneUpdate"] = false;
                var lips = new Vector3(.02f, 1.5f, .09f);
                var gone = shift is { } by ? Vector3.Transform(lips, by) - lips : new(float.NaN);
                return (Vector3.Distance(gone, new(0, wants, 0)) < 1e-4f, gone);
            });
        Case("...and a body made for the arms: another skeleton's isn't taken for it", () => {
            var (_, p, _, _) = Skinned();
            var made = Headless.New("ArmBody", ("Rig", Rig(p)), ("Main", 2));
            bool Its() => (bool)Of("Arms").GetMethod("SkeletonOf", Headless.Any)!.Invoke(null, [made, Headless.View(Ptr(p))])!;
            var same = Its();
            Phase();
            var next = Its();
            p.Make(another);
            Phase();
            h["inBoneUpdate"] = false;
            return (same && next && !Its(), $"{same} {next}");
        });
        Case("...somebody's skin let go of: nothing's kept of where it was", () => {
            var (who, p, _, skin) = Skinned();
            _ = PointOn(who, p, skin, 0);
            var kept = (IDictionary)Headless.Field(Of("SkinNow"), "kept")!.GetValue(h.Get("skinNow"))!;
            var was = kept.Contains(who);
            Call("SayDropped", who);
            h["inBoneUpdate"] = false;
            return (was && !kept.Contains(who), was);
        });
        h["inBoneUpdate"] = false;

        // ---- where a bone starts from
        Case("sat down with the hips noted half way there, then never again: put back to their start each frame, they stay sat (UB15)", () => {
            var body = BodyOf();
            var half = At(new(0, .70f, 0), Quaternion.Identity);
            h["renderFrame"] = 2000;
            Note(body, 0, At(new(0, .95f, 0), Quaternion.Identity), half);
            var most = 0f;
            for(var frame = 1; frame <= 100; frame++) {
                h["renderFrame"] = 2000 + frame;
                // (the seat's not where they were half way: a breath of 0.05 mm about it)
                var sat = At(new(0, .55f + .00005f * MathF.Sin(frame / 9f), 0), Quaternion.Identity);
                var start = StartOf(body, 0, sat);
                most = MathF.Max(most, MathF.Abs(start.Translation.Y - sat.Translation.Y));
                DrawnAs(body, start);
            }
            return (most < .001f, $"{most * 1000:0.0} mm off the seat");
        });

        Case("a jiggle still on a bone: found twice, once missed by the drawn pose, then the counts start over", () => {
            (int Found, int Missed) Take() => ((int, int))Call("TakeJiggleCounts")!;
            var body = BodyOf();
            var (under, ours) = (At(Vector3.UnitY, Round(0)), At(Vector3.UnitY, Round(20)));
            Note(body, 0, under, ours, "Jiggled");
            Take();
            var first = StartOf(body, 0, ours);
            DrawnAs(body, ours);
            var second = StartOf(body, 0, ours);
            var fresh = StartOf(body, 0, At(Vector3.UnitY, Round(40)));
            var counts = Take();
            return (SameTurn(first, under) && SameTurn(second, under) && !SameTurn(fresh, under) && counts == (2, 1) && Take() == (0, 0), counts);
        });
        Case("a slap, the arm home, another one: the second doesn't begin with the collarbone where the first left it (BUG-flick)", () => {
            // (what ApplyHandSet does with the slapping arm's collarbone, at 60 frames a second: put back to its start, moved with the slap, noted. The
            // body sways as it stands, 5 mm to each side in 4 s; the collarbones are taken to be 6 cm apart)
            var body = BodyOf();
            var (most, was) = (0f, 0f);
            for(var frame = 0; frame < 200; frame++) {
                h["renderFrame"] = 1000 + frame;
                var sway = .005f * MathF.Sin(frame / 60f * MathF.Tau / 4);
                var bone = At(new(.03f, 1.3f, sway), Quaternion.Identity);
                var since = frame % 100;
                if(since < 55) {
                    var start = StartOf(body, 0, bone);
                    bone = start;
                    bone.Translation.Z += .004f * MathF.Sin(MathF.PI * since / 54);
                    Note(body, 0, start, bone);
                }
                DrawnAs(body, bone);
                // (the other one's as animated)
                var line = MathF.Atan2(bone.Translation.Z - sway, .06f) * 180 / MathF.PI;
                if(frame >= 100 && since < 3) most = MathF.Max(most, MathF.Abs(line - was));
                was = line;
            }
            return (most < .5f, $"{most:0.00} degrees in a frame");
        });
        Case("a bone not posed again by the game: from what was under our change - however long ago as we left it, only the frame after as others changed it", () => {
            var body = BodyOf();
            var (under, ours, drawn) = (At(Vector3.UnitY, Round(0)), At(Vector3.UnitY, Round(20)), At(Vector3.UnitY, Round(25)));
            bool Under(int frame, hkQsTransformf now) { h["renderFrame"] = frame; return SameTurn(StartOf(body, 0, now), under); }
            h["renderFrame"] = 2000;
            Note(body, 0, under, ours);
            DrawnAs(body, drawn);
            var next = Under(2001, ours) && Under(2001, drawn);
            var later = Under(2060, ours) && !Under(2060, drawn);
            var posed = !Under(2001, At(Vector3.UnitY, Round(40)));
            return (next && later && posed, $"{next} {later} {posed}");
        });

        Case("frozen starts: the head watch leaves both counts for the fingers, then they're gone even with logging off", () => {
            (int, int) Counts() => ((int, int))Of("Skeletons").GetProperty("FrozenStarts", Headless.Any)!.GetValue(null)!;
            Call("TakeFrozenStarts");
            var body = BodyOf();
            var (ours, drawn) = (At(Vector3.UnitY, Round(20)), At(Vector3.UnitY, Round(25)));
            Note(body, 0, At(Vector3.UnitY, Round(0)), ours);
            DrawnAs(body, drawn);
            StartOf(body, 0, ours);
            StartOf(body, 0, ours);
            StartOf(body, 0, drawn);
            Of("HeadWatch").GetMethod("End", Headless.Any)!.Invoke(h.Get("headWatch"), null);
            var before = Counts();
            Of("JitterWatch").GetMethod("WatchFingers", Headless.Any)!.Invoke(h.Get("jitterWatch"), null);
            return (before == (2, 1) && Counts() == (0, 0), $"{before} -> {Counts()}");
        });

        // ---- how many
        Case("more than there's room for: the ones not asked for the longest go, those of this phase stay", () => {
            var kept = new Place(2).Make(Chain(1, 0, "kept"));
            Phase();
            var rig = Rig(kept);
            var others = Enumerable.Range(0, 1200).Select(i => new Place(1).Make(Chain(i, 0, "x"))).ToArray();
            for(var i = 0; i < others.Length; i++) {
                if(i % 100 == 0) { Phase(); if(Rig(kept) != rig) return (false, $"the one in use went, at {i}"); }
                Rig(others[i]);
            }
            var count = (int)Of("Skeletons").GetProperty("Count", Headless.Any)!.GetValue(null)!;
            return (count is > 700 and <= 1024 && Rig(kept) == rig, count);
        });

        BoneAndFingerShapes();
        MouthsAndHoles(write);
        FacesWorn(write);

        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
