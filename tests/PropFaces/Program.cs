using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy.Tests;

// What a prop does to the face: where the lips meet, the head tipped back or turned to something, a swallow, what the face says. The
// built dll outside the game (tests/Contracts/Headless.cs), on a made-up body and made-up lips. numbers.txt was written by the build
// before any of it was taken out of Plugin (ec566ae).
//   dotnet run            today's Debug build
//   dotnet run -- write   numbers.txt anew: only for a new case, never to make this pass
internal static unsafe class Program {
    private static readonly Vector3 Stood = new(100, 5, 80);
    private static readonly List<(string Name, double[] Numbers)> seen = new();
    private static Headless h = null!;
    private static nint me;
    private static int frame = 100, failed;

    private static void Check(bool right, string what, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args is ["write"]);   // (Dalamud's types are there only from here on)
    }

    private static int Run(bool write) {
        Lips();
        Start();
        Heads();
        Forgotten();
        var file = Path.Combine(Headless.Meta("Here"), "numbers.txt");
        if(write) File.WriteAllLines(file, seen.Select(s => $"{s.Name}: {string.Join(' ', s.Numbers.Select(n => n.ToString("0.######", CultureInfo.InvariantCulture)))}"));
        var were = File.ReadAllLines(file).Select(l => l.Split(": ")).ToDictionary(l => l[0], l => l[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray());
        Check(were.Keys.Order().SequenceEqual(seen.Select(s => s.Name).Order()), "the cases are those of numbers.txt");
        foreach(var part in seen.GroupBy(s => s.Name.Split(',')[0])) {
            var off = part.Where(s => !were.TryGetValue(s.Name, out var was) || was.Length != s.Numbers.Length || was.Zip(s.Numbers).Any(p => !(Math.Abs(p.First - p.Second) < 2e-5))).Select(s => s.Name).ToList();
            Check(off.Count == 0, $"{part.Key}: the numbers it gave, {part.Count()} times", string.Join("; ", off.Take(5)));
        }
        foreach(var e in h.Errors.Where(e => e.Contains("props]"))) Check(false, e[..Math.Min(e.Length, 1500)]);
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---- by name, wherever it is

    private static object? Of(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on);
    /// <summary>Who may have it: what was taken out of the plugin for the face with a prop, or the plugin itself.</summary>
    private static IEnumerable<object> Owners() {
        if(Headless.Field(Headless.PluginType, "propFaces")?.GetValue(h.Plugin) is { } faces) {
            yield return faces;
            foreach(var part in new[] { "Mouths", "Heads" }) if(Headless.Field(faces.GetType(), part)?.GetValue(faces) is { } its) yield return its;
        }
        yield return h.Plugin;
    }
    /// <summary>(More names with a | between: whichever there is.)</summary>
    private static IDictionary Kept(string names) => (IDictionary)names.Split('|').SelectMany(n => Owners().Where(o => Headless.Field(o.GetType(), n) != null).Select(o => Of(o, n)!)).First();
    private static object? Ask(string names, params object?[] args) {
        foreach(var name in names.Split('|')) foreach(var on in Owners())
            if(on.GetType().GetMethods(Headless.Any).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == args.Length) is { } method) return method.Invoke(on, args);
        throw new MissingMethodException(names);
    }
    private static IEnumerable<Type> Ours => Headless.Dll.GetTypes().Where(t => t.FullName!.StartsWith("GrabbySlappy.") && !t.Name.Contains('<'));
    private static Type Kind(string name) => Ours.Single(t => t.Name == name);
    /// <summary>One without the game in it.</summary>
    private static MethodInfo Plain(string name) => Ours.SelectMany(t => t.GetMethods(Headless.Any | BindingFlags.DeclaredOnly)).Single(m => m.Name == name && m.IsStatic);

    private static IEnumerable<double> Numbers(object? of) => of switch {
        null => [],
        float f => [f],
        int i => [i],
        bool b => [b ? 1 : 0],
        Vector3 v => [v.X, v.Y, v.Z],
        Quaternion q => [q.X, q.Y, q.Z, q.W],
        ITuple t => Enumerable.Range(0, t.Length).SelectMany(i => Numbers(t[i])),
        Array a => a.Cast<object?>().SelectMany(Numbers),
        _ => throw new InvalidOperationException($"no numbers in {of}"),
    };
    private static void See(string name, object? of) => seen.Add((name, Numbers(of).ToArray()));

    // ---- a mouth's shape

    private delegate bool? Which(ReadOnlySpan<string> bones, ReadOnlySpan<float> weights);

    /// <summary>Two lips of so many points: they meet along a line that bows ahead, full or thin.</summary>
    private static IList Mouth(int across, float wide, float full, float apart) {
        var point = Kind("LipPoint");
        var lips = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(point))!;
        for(var i = 0; i < across; i++) for(var row = 0; row < 5; row++) foreach(var upper in new[] { true, false }) {
            var x = (i / (across - 1f) * 2 - 1) * wide;
            var side = 1 - x * x / (wide * wide);
            var up = row / 4f;
            var at = new Vector3(x, (upper ? 1 : -1.2f) * (apart / 2 + up * full * (.3f + .7f * side)) + .0007f, .012f * side + MathF.Sin(up * MathF.PI) * full * .7f);
            lips.Add(Activator.CreateInstance(point, at, upper));
        }
        return lips;
    }

    private static void Lips() {
        var which = Plain("LipOf").CreateDelegate<Which>();
        foreach(var (bones, weights) in new (string[], float[])[] {
            (["j_f_ulip_01_l", "j_kao"], [.6f, .4f]), (["j_f_umlip_01_r"], [1]), (["j_f_dlip_02_l", "j_f_ulip_01_l"], [.7f, .3f]), (["j_f_dmlip_01_l"], [.3f]),
            (["j_f_dlip_01_l", "j_f_ulip_01_l"], [.5f, .5f]), (["j_f_hoho_l"], [1]), (["j_f_ulip_01_l"], [.2f]), ([], []) })
            See($"which lip, {string.Join('+', bones)} {string.Join('+', weights.Select(w => w.ToString(CultureInfo.InvariantCulture)))}", which(bones, weights) is { } up ? up ? 1 : -1 : 0);
        var shape = Kind("RpMouthShape");
        foreach(var (name, lips) in new[] { ("usual", Mouth(15, .024f, .008f, .0006f)), ("full", Mouth(21, .027f, .013f, .0004f)), ("thin", Mouth(15, .022f, .004f, .0002f)), ("coarse", Mouth(4, .024f, .008f, .0006f)), ("open", Mouth(15, .024f, .008f, .012f)), ("next to none", Mouth(2, .02f, .008f, 0)) }) {
            var seam = (Vector3?)Plain("LipSeam").Invoke(null, [lips]);
            See($"where the lips meet, {name}", seam);
            if(seam is not { } at) continue;
            var under = (Array)Plain("LipUnder").Invoke(null, [lips, at])!;
            var side = (Vector3?)Plain("LipSide").Invoke(null, [lips, at]);
            See($"under them, {name}", under);
            See($"out to a corner, {name}", side);
            foreach(var thick in new[] { .003f, .0045f, .009f }) See($"how one hangs, {name} {thick.ToString(CultureInfo.InvariantCulture)}", Plain("LipHang").Invoke(null, [Activator.CreateInstance(shape, at, under, side), thick]));
        }
        // (a lower lip that stands out, one it lies on)
        foreach(var (name, high) in new[] { ("over a lip that stands out", -.0012f), ("over one that's in its way", .0010f) }) foreach(var thick in new[] { .003f, .0045f, .009f })
            See($"how one hangs, {name} {thick.ToString(CultureInfo.InvariantCulture)}", Plain("LipHang").Invoke(null, [Activator.CreateInstance(shape, Vector3.Zero, new[] { (.0055f, high), (.009f, high - .002f) }, null), thick]));
    }

    // ---- the head

    private static void Start() {
        h = Headless.Start();
        // (the game's camera: what it's asked for is where that's kept)
        var place = (nint*)NativeMemory.AllocZeroed(16);
        *place = (nint)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
        var camera = (Camera*)NativeMemory.AllocZeroed((nuint)sizeof(Camera));
        CameraManager.Instance()->Cameras[0] = camera;
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position = Stood + new Vector3(0, 2.2f, -3.5f);
        var who = Headless.Someone("Testa Probe", 0, Stood);
        me = who.Address;
        Headless.Around(who);
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        Body.Give(me, Stood);
        using(var zip = ZipFile.OpenRead(Path.Combine(Path.GetDirectoryName(Headless.Dll.Location)!, "GrabbySlappy.RpProps.zip"))) zip.GetEntry("catalog.json")!.ExtractToFile(Path.Combine(h.Folder, "catalog.json"), true);
        Headless.Set(h.Its("propPack"), "rigs", Headless.Dll.GetType("SlappyProps.PropRig")!.GetMethod("Load", Headless.Any)!.Invoke(null, [Path.Combine(h.Folder, "catalog.json")]));
        var takes = Headless.PluginType.GetMethods(Headless.Any).Single(m => m.Name == "RpEquip");
        object?[] a = [me, 0, "rp_cigarette", 1f, null, .. takes.GetParameters().Skip(5).Select(p => p.DefaultValue)];
        if(takes.Invoke(h.Plugin, a) == null) throw new InvalidOperationException($"it couldn't be taken: {a[4]}");
        pose = Headless.PluginType.GetMethod("PoseRpProps", Headless.Any)!.CreateDelegate<Action>(h.Plugin);
        drawn = Headless.PluginType.GetMethod("RecordRpHeads", Headless.Any)!.CreateDelegate<Action>(h.Plugin);
    }
    private static Action pose = null!, drawn = null!;

    private static object Cue(params (string Name, object Value)[] of) {
        var make = Headless.Dll.GetType("SlappyProps.FaceCue")!.GetConstructors().MaxBy(c => c.GetParameters().Length)!;
        return make.Invoke(make.GetParameters().Select(p => p.Name == "Actor" ? (long)me : of.FirstOrDefault(o => o.Name == p.Name).Value ?? (p.ParameterType == typeof(float) ? p.Name == "Show" ? 1f : 0f : Activator.CreateInstance(p.ParameterType))).ToArray());
    }

    private static int BoneAt(string name) { for(var i = 0; i < Body.Pose->Skeleton->Bones.Length; i++) if(Body.Pose->Skeleton->Bones[i].Name.String == name) return i; throw new KeyNotFoundException(name); }
    private static object[] Bone(string name) { var b = Body.Pose->ModelPose[BoneAt(name)]; return [b.Translation.X, b.Translation.Y, b.Translation.Z, b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W, b.Scale.X, b.Scale.Y, b.Scale.Z]; }

    private static bool phone;
    /// <summary>One frame: the props' step, then what's put on the face for the next one, and the throat.</summary>
    /// <param name="after">What others do to the head once we're done.</param>
    private static void Frame(object? cue, object? throat = null, Vector3 after = default) {
        var scene = h.Get("rpScene")!;
        h["renderFrame"] = ++frame;
        h["lastDt"] = 1 / 60f;
        Body.Stand();
        ((IDictionary)h.Get("handsPosedNow")!).Clear();
        if(phone) Phoned();
        pose();
        var (faces, throats) = ((IList)Of(scene, "faces")!, (IDictionary)Of(scene, "throats")!);
        faces.Clear();
        if(cue != null) faces.Add(cue);
        throats.Clear();
        if(throat != null) throats[(long)me] = throat;
        Ask("RpThroats|Throats");
        ref var head = ref Body.Pose->ModelPose.Data[BoneAt("j_kao")];
        (head.Translation.X, head.Translation.Y, head.Translation.Z) = (head.Translation.X + after.X, head.Translation.Y + after.Y, head.Translation.Z + after.Z);
        drawn();
    }

    /// <summary>A phone has turned the head this frame, and moved it.</summary>
    private static void Phoned() {
        ((IDictionary)h.Get("phoneTurnedAt")!)[me] = frame;
        ref var head = ref Body.Pose->ModelPose.Data[BoneAt("j_kao")];
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .4f) * new Quaternion(head.Rotation.X, head.Rotation.Y, head.Rotation.Z, head.Rotation.W);
        (head.Rotation.X, head.Rotation.Y, head.Rotation.Z, head.Rotation.W) = (turned.X, turned.Y, turned.Z, turned.W);
        ((IDictionary)h.Get("phoneMoved")!)[me] = (frame, new HashSet<int> { BoneAt("j_kubi"), BoneAt("j_kao") });
    }

    private const string Backs = "rpHeads|backs", Gazes = "rpGazes|gazes", Mouths = "rpMouths|read", Known = "rpLips|drawnLips", Seams = "rpSeams|seams", Offs = "rpLipsOff|offs", Look = "RpLookTo|LookAt";

    private static void Said(string name) {
        See($"the neck, {name}", Bone("j_kubi"));
        See($"the head, {name}", Bone("j_kao"));
        See($"back by, {name}", Kept(Backs)[me]);
        See($"its eyes on, {name}", Kept(Gazes)[me] is ITuple g ? new[] { g[0], g[4] } : null);
        See($"the lips, {name}", Kept(Known)[me] is ITuple l ? new[] { Of(l[0]!, "At"), Of(l[0]!, "Turn"), l[1] } : null);
        See($"where they meet, {name}", Kept(Seams)[me]);
        See($"off the bones, {name}", Kept(Offs)[me] is ITuple o ? new[] { o[0], o[1], o[2] } : null);
        See($"the face, {name}", Face(Ask("RpFaceFor|FaceFor", me)));
    }
    private static object?[]? Face(object? said) => said == null ? null : new[] { "Weight", "Lids", "Smile", "Open", "Prop", "Pucker", "Hollow", "Swallow", "Round" }.Select(n => Of(said, n)).ToArray();

    private static void Heads() {
        void Go(string name, int frames, object? cue, object? throat = null, Vector3 after = default) {
            for(var i = 0; i < frames; i++) { Frame(cue, throat, after); if(i % 8 == 1) Said($"{name} {i}"); }
        }
        Go("still", 10, null);
        // (a face that's been read)
        var shape = Activator.CreateInstance(Kind("RpMouthShape"), new Vector3(0, .002f, .006f), new[] { (.002f, -.001f), (.006f, -.004f) }, (Vector3?)new Vector3(.013f, -.001f, -.005f));
        var its = Activator.CreateInstance(Kind("RpMouthRead"), true)!;
        Headless.Set(its, "Key", "made up"); Headless.Set(its, "Shape", shape); Headless.Set(its, "Looked", long.MaxValue / 2);
        Kept(Mouths)[me] = its;
        Go("a mouth read", 24, null);
        var gulp = Activator.CreateInstance(Headless.Dll.GetTypes().Single(t => t.Name == "RpGulp").GetNestedType("Throat", Headless.Any)!, 0f, .8f, .6f, .5f, 0f);
        Go("tipped back", 40, Cue(("Back", 1f), ("Mouth", .5f), ("Pucker", .4f), ("Round", .004f), ("Show", .8f), ("Swallow", .3f)), gulp);
        Go("back again", 60, Cue(("Inhale", .7f), ("Lids", .2f), ("Smile", .5f)));
        Go("eyes on one", 48, Cue(("Look", new Vector3(.5f, -.2f, .6f)), ("Looks", .9f)));
        Go("on nothing", 24, null);
        Ask(Look, me, Stood + new Vector3(-.9f, .6f, .8f), 1000f);
        Go("on a place", 48, null);
        Ask(Look, me, Stood + new Vector3(1.4f, 1.8f, .4f), 1000f);
        Go("on another", 48, null);
        Ask(Look, me, Stood, -1f);
        Go("let go of", 90, null);
        Go("moved after us", 60, Cue(("Back", .4f)), null, new Vector3(.004f, .012f, .02f));
        Go("not any more", 40, null);
        phone = true;
        Go("a phone up", 40, Cue(("Back", 1f), ("Look", new Vector3(.5f, 0, .6f)), ("Looks", 1f)));
        phone = false;
        Go("and down", 90, null);
        Check(!Kept(Backs).Contains(me) && !Kept(Gazes).Contains(me), "a head that's back where it was isn't gone on with");
        Frame(Cue(("Mouth", .5f), ("Show", .9f)));
        void Over(string what, bool mouth = false) => See($"over a DPS's face, {what}", Face(Ask("RpFaceOver|FaceOver", me, Headless.New("FaceMood", ("Mouth", mouth)))));
        Over("a sip");
        Over("something in the mouth", true);
        h["phoneUp"] = true;
        Headless.Set(h.Its("heldFaces"), "myFace", 3);
        Over("yours by the phone");
        h["phoneUp"] = false;
        Headless.Set(h.Its("heldFaces"), "myFace", 0);
        h["Enabled"] = false;
        Over("turned off");
        h["Enabled"] = true;
    }

    /// <summary>Somebody let go of: nothing's left of their face.</summary>
    private static void Forgotten() {
        var all = new[] { Backs, Gazes, Known, Seams, Offs, Mouths };
        string Those(bool there) => string.Join(", ", all.Where(n => Kept(n).Contains(me) == there));
        Ask(Look, me, Stood + Vector3.UnitZ, 1000f);
        for(var i = 0; i < 5; i++) Frame(Cue(("Back", 1f)));
        Check(Those(false) == "", "a face with a prop is known", Those(false));
        h.Call("RpForget", me);
        Check(Those(true) == "", "forgotten, there's nothing left of it", Those(true));
    }
}
