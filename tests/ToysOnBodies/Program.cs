using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;
using DrawObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using RenderSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using PartialSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.PartialSkeleton;

namespace GrabbySlappy.Tests;

// The toy remote's toys on a body: where each one's put, bone by bone, what's asked for to draw it, the hum, and how the body takes it. The built
// dll outside the game (tests/Contracts/Headless.cs), on a made-up body with a made-up skin on its shaft and breasts. numbers.txt was written by the
// build before any of it was taken out of Plugin (7979c473), the jiggle by 2a1b045c.
//   dotnet run            today's Debug build
//   dotnet run -- write   numbers.txt anew: only for a new case, never to make this pass
internal static unsafe partial class Program {
    private const int Vibe = 0, Plug = 1, Ring = 2, Clamps = 3, Slots = 50;
    private static readonly Vector3 Stood = new(100, 5, 80);
    private static readonly string[] Named = ["the vibrator", "the plug", "the ring", "the clamps"];
    private static readonly List<(string Name, double[] Numbers)> seen = new();
    private static Headless h = null!;
    private static nint me;
    private static readonly Toy[] toys = new Toy[4];
    private static int failed;

    private static void Check(bool right, string what, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(args is ["held", _, var dll] ? dll : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        if(args is ["held", var file, ..]) return WriteHeld(file);
        return Run(args is ["write"]);   // (Dalamud's types are there only from here on)
    }

    private static int Run(bool write) {
        Start();
        Places();
        Frames();
        Leaves();
        Takes();
        Own();
        Jiggle();
        Fails();
        Forgets();
        RemoteFrames();
        WornFiles();
        HeldToys();
        var file = Path.Combine(Headless.Meta("Here"), "numbers.txt");
        if(write) File.WriteAllLines(file, seen.Select(s => $"{s.Name}: {string.Join(' ', s.Numbers.Select(n => n.ToString("0.######", CultureInfo.InvariantCulture)))}"));
        var were = File.ReadAllLines(file).Select(l => l.Split(": ")).ToDictionary(l => l[0], l => l[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray());
        Check(were.Keys.Order().SequenceEqual(seen.Select(s => s.Name).Order()), "the cases are those of numbers.txt");
        foreach(var part in seen.GroupBy(s => s.Name.Split(',')[0])) {
            var off = part.Where(s => !were.TryGetValue(s.Name, out var was) || was.Length != s.Numbers.Length || was.Zip(s.Numbers).Any(p => !(Math.Abs(p.First - p.Second) < 2e-5))).Select(s => s.Name).ToList();
            Check(off.Count == 0, $"{part.Key}: the numbers it gave, {part.Count()} times", string.Join("; ", off.Take(5)));
        }
        foreach(var e in h.Errors.Where(e => ToyError(e) && e != madeToFail)) Check(false, e[..Math.Min(e.Length, 1500)]);
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---- by name, wherever it is

    /// <summary>Whoever has it: what was taken out of the plugin for the toys on bodies, or the plugin itself.</summary>
    private static object Owner(Func<Type, bool> has) => Headless.Field(Headless.PluginType, "toysOnBodies")?.GetValue(h.Plugin) is { } its && has(its.GetType()) ? its : h.Plugin;
    private static object? Kept(string name) { var on = Owner(t => Headless.Field(t, name) != null); return Headless.Field(on.GetType(), name)!.GetValue(on); }
    private static void Keep(string name, object value) => Headless.Set(Owner(t => Headless.Field(t, name) != null), name, value);
    /// <summary>(More names with a | between: whichever there is.)</summary>
    private static object? Ask(string names, params object?[] args) {
        foreach(var name in names.Split('|')) {
            bool Fits(MethodInfo m) => m.Name == name && m.GetParameters().Length == args.Length;
            var on = Owner(t => t.GetMethods(Headless.Any).Any(Fits));
            if(on.GetType().GetMethods(Headless.Any).FirstOrDefault(Fits) is { } method) return method.Invoke(on, args);
        }
        throw new MissingMethodException(names);
    }
    private static object? Of(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on);

    private static IEnumerable<double> Numbers(object? of) => of switch {
        null => [],
        float f => [f],
        double d => [d],
        int i => [i],
        bool b => [b ? 1 : 0],
        Vector3 v => [v.X, v.Y, v.Z],
        ITuple t => Enumerable.Range(0, t.Length).SelectMany(i => Numbers(t[i])),
        IEnumerable a => a.Cast<object?>().SelectMany(Numbers),
        _ => throw new InvalidOperationException($"no numbers in {of}"),
    };
    private static void See(string name, object? of) => seen.Add((name, Numbers(of).ToArray()));

    // ---- who's there

    private static T* Room<T>(int count) where T : unmanaged { var at = (T*)NativeMemory.AlignedAlloc((nuint)(sizeof(T) * count), 16); NativeMemory.Clear(at, (nuint)(sizeof(T) * count)); return at; }

    /// <summary>A stand-in that's drawn: sixteen bones, each at rest a bit on from the last and turned a bit more.</summary>
    private sealed class Toy {
        public readonly Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter Who;
        public readonly hkaPose* Pose = Room<hkaPose>(1);
        public readonly RenderSkeleton* Skeleton = Room<RenderSkeleton>(1);
        private const int Bones = 17;

        public Toy(int slot, nint like) {
            Who = Headless.Someone("", slot, default);
            var rig = Room<hkaSkeleton>(1);
            var named = Room<hkaBone>(Bones);
            var parents = Room<short>(Bones);
            hkQsTransformf* rest = Room<hkQsTransformf>(Bones), model = Room<hkQsTransformf>(Bones);
            for(var i = 0; i < Bones; i++) {
                var name = Encoding.UTF8.GetBytes((i == 0 ? "n_root" : $"j_leash_{i - 1:00}") + "\0");
                var text = Room<byte>(name.Length);
                name.CopyTo(new Span<byte>(text, name.Length));
                *(nint*)&named[i].Name = (nint)text;
                parents[i] = (short)(i - 1);
                var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, .02f * i);
                (rest[i].Translation.Y, rest[i].Translation.Z) = (.001f * (i % 3), i == 0 ? 0 : .0127f);
                (rest[i].Rotation.X, rest[i].Rotation.Y, rest[i].Rotation.Z, rest[i].Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
                (rest[i].Scale.X, rest[i].Scale.Y, rest[i].Scale.Z) = (1, 1, 1);
            }
            rig->Bones.Data = named; rig->Bones.Length = Bones;
            rig->ReferencePose.Data = rest; rig->ReferencePose.Length = Bones;
            rig->ParentIndices.Data = parents; rig->ParentIndices.Length = Bones;
            Pose->ModelPose.Data = model; Pose->ModelPose.Length = Bones;
            Pose->LocalPose.Data = Room<hkQsTransformf>(Bones); Pose->LocalPose.Length = Bones;
            Pose->Skeleton = rig;
            Pose->ModelInSync = 1;
            var partial = Room<PartialSkeleton>(1);
            partial->HavokPoses[0] = (ulong)Pose;
            Skeleton->PartialSkeletons = partial;
            Skeleton->PartialSkeletonCount = 1;
            Skeleton->Transform.Rotation = Quaternion.Identity;
            Skeleton->Transform.Scale = Vector3.One;
            var drawn = (CharacterBase*)Room<FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human>(1);
            *(nint*)drawn = *(nint*)((GameObject*)like)->DrawObject;   // (what the body's asked is answered the same)
            drawn->Skeleton = Skeleton;
            ((GameObject*)Who.Address)->DrawObject = (DrawObject*)drawn;
        }

        public void Forget() => new Span<hkQsTransformf>(Pose->ModelPose.Data, Bones).Clear();
        public bool Posed => Pose->ModelPose[1].Scale.X != 0;
        /// <summary>Where it stands against the body, and its bones as they are.</summary>
        public IEnumerable<double> Now() {
            var all = new List<double>(Numbers((Vector3)Skeleton->Transform.Position - Stood)) { Skeleton->Transform.Scale.X };
            for(var i = 1; i < Bones; i++) {
                var b = Pose->ModelPose[i];
                all.AddRange([b.Translation.X, b.Translation.Y, b.Translation.Z, b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W, b.Scale.X]);
            }
            return all;
        }
    }

    private static void Start() {
        h = Headless.Start();
        var who = Headless.Someone("Testa Probe", 0, Stood);
        me = who.Address;
        Headless.Around(who);
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        Body.Give(me, Stood);
        Body.Skeleton->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .7f);
        for(var i = 0; i < 4; i++) toys[i] = new Toy(i + 2, me);
        Headless.Around([who, .. toys.Select(t => t.Who)]);
        h["Enabled"] = true;
        h["RpLoose"] = false;
        h.Put("standIns.ours", toys.SelectMany((t, i) => new object[] { new object[] { me, Slots + i },
            Headless.New("StandIns+StandIn", ("Address", t.Who.Address), ("Stage", 2), ("FileChecked", true), ("DrawnAt", DateTime.UtcNow)) }).ToArray());
        Phase();
        Dress();
        h.Put("measuredFrom", me, new object[] { h.Call("looks.Look", me, 0UL)!, 0f, true, 0u, 0UL });   // (the made-up skin has no model files)
    }
    private static void Phase() => Headless.Dll.GetType("GrabbySlappy.Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);

    /// <summary>A skin read of it, made up: a round shaft, thinner to its tip, and a breast's front on either side.</summary>
    private static void Dress() {
        var skins = h.Get("skins")!;
        IDictionary There() => (IDictionary)Of(skins, "there")!;
        for(var i = 0; i < 20 && !(There().Contains(me) && (bool)Of(There()[me]!, "Done")!); i++) { h.Call("TidySkins"); skins.GetType().GetMethod("Ask", Headless.Any)!.Invoke(skins, [me, false]); }
        var cloud = There()[me]!;
        var (bones, points) = ((IList)Of(cloud, "BoneNames")!, (IList)Of(cloud, "Vertices")!);
        // (no model files, so no outfit to take the bones at rest from: straight from the body's own)
        var rest = (Dictionary<string, (Vector3, Quaternion, Vector3)>)Of(cloud, "Rest")!;
        var rig = h.Call("FindRig", Pointer.Box(Body.Pose->Skeleton, typeof(hkaSkeleton*)), true)!;
        foreach(var bone in (Array)rig.GetType().GetProperty("Rest", Headless.Any)!.GetValue(rig)!)
            rest[(string)Prop(bone!, "Name")] = ((Vector3, Quaternion, Vector3))Prop(bone!, "Model");
        static object Prop(object on, string name) => on.GetType().GetProperty(name, Headless.Any)!.GetValue(on)!;
        foreach(var bone in new[] { "iv_ochinko_a", "iv_ochinko_b", "iv_ochinko_c", "iv_ochinko_d", "iv_ochinko_e", "iv_ochinko_f", "j_mune_l", "j_mune_r" }) bones.Add(bone);
        void Point(Vector3 at, Vector3 normal, int bone, int next, float share, string kind, float t, string part) => points.Add(Headless.New("SkinVertex", ("Rest", at), ("RestNormal", normal),
            ("Bones", new[] { bone, next }), ("Weights", new[] { 1 - share, share }), ("Kind", Enum.Parse(Headless.Dll.GetType("GrabbySlappy.ZoneKind")!, kind)), ("T", t), ("Chain", kind == "Penis" ? 0 : -1), ("PartBone", part), ("Index", points.Count)));
        for(var ring = 0; ring <= 40; ring++) {
            var t = ring / 40f;
            var (bone, share) = (Math.Min((int)(t * 5), 4), t * 5 - Math.Min((int)(t * 5), 4));
            for(var k = 0; k < 12; k++) {
                var (sin, cos) = MathF.SinCos(k * MathF.Tau / 12);
                var way = new Vector3(cos, sin, 0);
                Point(new Vector3(0, .93f - .02f * t, .09f + .15f * t) + way * (.018f - .004f * t), way, bone, bone + 1, share, "Penis", t, "iv_ochinko_a");
            }
        }
        foreach(var side in new[] { 1, -1 }) for(var x = -3; x <= 3; x++) for(var y = -3; y <= 3; y++) {
            var off = new Vector3(side * x * .01f, y * .01f, .05f - (x * x + y * y) * .0015f);
            Point(new Vector3(side * .075f, 1.24f, .06f) + off, Vector3.Normalize(off), side > 0 ? 6 : 7, side > 0 ? 6 : 7, 0, "Breasts", float.NaN, side > 0 ? "j_mune_l" : "j_mune_r");
        }
    }

    private static object Gear(params (string, object?)[] with) => Headless.New("RemoteToyGear", [("On", true), .. with]);

    /// <summary>What's buzzing on you: these toys, that strong.</summary>
    private static object RunOf(float felt, params (int Kind, object Gear)[] all) {
        var run = Headless.New("ToyRun", ("Receiver", me), ("Mine", true), ("Active", felt > 0), ("Most", felt));
        foreach(var (kind, gear) in all) { ((Array)Of(run, "Gear")!).SetValue(gear, kind); ((float[])Of(run, "Felt")!)[kind] = felt; }
        return run;
    }
    private static void Buzzing(params object[] runs) {
        var all = Array.CreateInstance(Headless.New("ToyRun").GetType(), runs.Length);
        runs.CopyTo(all, 0);
        h["toyRuns"] = all;
    }

    private static Action Step(string name) {
        var lists = h.Get("frames.frameLists")!;
        var bones = lists.GetType().GetProperty("Bones", Headless.Any)!;
        foreach(var step in (Array)Headless.Field(bones.PropertyType, "steps")!.GetValue(bones.GetValue(lists))!)
            if((string)Of(step, "Name")! == name) return (Action)Of(step, "Run")!;
        throw new MissingMemberException(name);
    }

    private static int frame = 100;
    private static void NextFrame() {
        h["renderFrame"] = ++frame;
        h["lastDt"] = 1 / 60f;
        Body.Stand();
        foreach(var t in toys) t.Forget();
        Keep("toyRandom", new Random(5));
        // (the plugin's own chance: it can't be put in place, what's in it can)
        var chance = Headless.Dll.GetType("GrabbySlappy.FrameTime")!.GetField("random", Headless.Any)!.GetValue(null)!;
        var inner = typeof(Random).GetField("_impl", Headless.Any)!;
        inner.SetValue(chance, inner.GetValue(new Random(7)));
    }

    // ---- where each one goes

    private static void Places() {
        void Put(string how, int kind, float felt, params (string, object?)[] with) {
            NextFrame();
            Ask(new[] { "PlaceVibrator", "PlacePlugToy", "PlaceRingToy", "PlaceClampsToy" }[kind], me, Gear(with), felt);
            Check(toys[kind].Posed, $"{Named[kind]} {how}: posed");
            See($"{Named[kind]}, {how}", toys[kind].Now());
        }
        for(var kind = 0; kind < 4; kind++) {
            Put("as it comes", kind, 0);
            Put("buzzing", kind, .8f);
            Put("bigger and turned", kind, 0, ("Size", 1.4f), ("Spin", 35f));
            Put("moved", kind, 0, ("Offset", new Vector3(.01f, -.006f, .012f)));
        }
        foreach(var depth in new[] { 0f, .3f, 1f }) foreach(var spot in new[] { 0, 1 }) Put($"in {spot} by {depth.ToString(CultureInfo.InvariantCulture)}", Vibe, 0, ("Depth", depth), ("Spot", spot));
        Put("along the shaft", Ring, 0, ("Offset", new Vector3(0, 0, .09f)));
        // (their skin still being read: by the bones)
        var skin = ((IDictionary)Of(h.Get("skins")!, "there")!)[me]!;
        Headless.Set(skin, "Done", false);
        Put("with no skin read", Ring, 0);
        Put("with no skin read", Clamps, 0);
        Headless.Set(skin, "Done", true);
        var asked = ((IDictionary)h.Get("standIns.wants")!).Values.Cast<string>().Order().ToArray();
        Check(asked.Length == 4 && asked.All(a => a.StartsWith('r')), "each is asked for with a look of its own", string.Join(' ', asked));
        See("what's asked for, their looks", asked.SelectMany(a => a).Select(c => (int)c));
    }

    // ---- a frame of it, by the steps

    private static void Frames() {
        var (pose, clamps) = (Step("remote toys: pose"), Step("remote clamps"));
        var sounds = (IEnumerable)h.Get("soundPlayer.asked")!;
        void Go(params object[] runs) { NextFrame(); Buzzing(runs); pose(); clamps(); }
        string Shown() => string.Concat(toys.Select(t => t.Posed ? 'x' : '-'));
        var all = new[] { (Vibe, Gear()), (Plug, Gear()), (Ring, Gear()), (Clamps, Gear()) };
        sounds.GetType().GetMethod("Clear")!.Invoke(sounds, null);
        Go(RunOf(.5f, all));
        Check(Shown() == "xxxx", "all four on you", Shown());
        var heard = sounds.Cast<ITuple>().ToArray();
        Check(heard.Length == 4 && heard.All(s => ((string)s[0]!).StartsWith("vibe_") && Math.Abs((float)s[2]! - .55f) < 1e-5 && (nint)s[7]! == me), "each hums once, by how strong it is", string.Join(' ', heard.Select(s => $"{s[0]} {s[2]}")));
        Go(RunOf(.5f, all));
        Check(sounds.Cast<object>().Count() == 4, "...and not again in the next frame", sounds.Cast<object>().Count());
        Go(RunOf(0, all));
        Check(Shown() == "xxxx", "still on with nobody buzzing them", Shown());
        Go(RunOf(.5f, (Plug, Gear()), (Clamps, Gear(("On", false)))));
        Check(Shown() == "-x--", "only those that are on", Shown());
        h.Going("Dps", "dpsNow", [new object[] { toys[0].Who.Address, me, 1, Headless.New("DpsHole") }]);
        Go(RunOf(.5f, all));
        Check(Shown() == "x-xx", "somebody in the butthole: the plug's out of their way", Shown());
        h.Going("Dps", "dpsNow", []);
        Headless.Set(h.Get("testToy")!, "shown", 0);
        Go(RunOf(.5f, all));
        Check(Shown() == "-xxx", "your own test toy in the other: the vibrator is", Shown());
        Headless.Set(h.Get("testToy")!, "shown", -1);
        var shakes = (IDictionary)Kept(Shakes)!;
        Check(shakes.Contains(me), "how they take it is kept while it's on");
        Go();
        Check(Shown() == "----" && shakes.Count == 0, "none on anybody: nothing of it is", shakes.Count);
        // (a wand's on them: theirs stay)
        Go(RunOf(.5f, all));
        ((ISet<nint>)h.Get("toyPosing.wand.wandOn")!).Add(me);
        Go();
        Check(shakes.Contains(me), "...but whoever a wand's on");
        ((ISet<nint>)h.Get("toyPosing.wand.wandOn")!).Clear();
        Go(RunOf(.5f, all));
        h["Enabled"] = false;
        Go(RunOf(.5f, all));
        Check(Shown() == "----" && shakes.Count == 0, "turned off: none posed, nothing kept", Shown());
        h["Enabled"] = true;
    }

    // ---- what a frame leaves for the garbage collector

    private static void Leaves() {
        var (pose, clamps) = (Step("remote toys: pose"), Step("remote clamps"));
        long Of(params (int, object)[] on) {
            Buzzing(RunOf(.5f, on));
            var each = new long[41];
            for(var i = -20; i < each.Length; i++) {
                NextFrame();
                var (from, others) = (GC.GetAllocatedBytesForCurrentThread(), StandIn.Bytes);
                pose();
                clamps();
                if(i >= 0) each[i] = GC.GetAllocatedBytesForCurrentThread() - from - (StandIn.Bytes - others);
            }
            Array.Sort(each);
            return each[each.Length / 2];
        }
        // (what the game's stand-ins take to answer is taken off, a bit more than it is: below nothing is right, and a small array wouldn't show.
        // The ring: the shaft's line, a new list each time it's asked for)
        for(var kind = 0; kind < 4; kind++) {
            var bytes = Of((kind, Gear()));
            Check(bytes <= (kind == Ring ? 64 : 0), $"{Named[kind]} leaves nothing for the garbage collector", bytes);
        }
        var none = Of();
        Check(none <= 0, "...nor does somebody none's on", none);
    }

    // ---- how a body takes it

    private const string Shakes = "toyShakes";

    private static void Takes() {
        var drives = (IEnumerable)h.Get("faces.drives")!;
        var moans = (IEnumerable)h.Get("voices.impacts")!;
        void Go(string name, float shake, Func<int, float> most) {
            NextFrame();
            ((IDictionary)Kept(Shakes)!).Clear();
            ((IDictionary)h.Get("jiggles.jiggleRuns")!).Clear();
            drives.GetType().GetMethod("Clear")!.Invoke(drives, null);
            moans.GetType().GetMethod("Clear")!.Invoke(moans, null);
            for(var i = 0; i < 240; i++) {
                var run = RunOf(0);
                Headless.Set(run, "Most", most(i));
                Headless.Set(run, "Shake", shake);
                Ask("ToyReact", run, 1000 + i / 60.0);
                if(i % 40 != 39) continue;
                var kept = ((IDictionary)Kept(Shakes)!)[me]!;
                See($"a body {name}, when next {i}", new[] { "NextQuiver", "NextTremble", "NextMoan", "NextFace", "MostWas" }.Select(f => Of(kept, f)));
                if(((IDictionary)h.Get("jiggles.jiggleRuns")!)[me] is not { } jiggle) continue;
                foreach(var spring in new[] { "Hips", "Upper" }) See($"a body {name}, {spring} {i}", new[] { "torsoIn", "headIn" }.Select(f => Of(Of(jiggle, spring)!, f)));
                See($"a body {name}, its flesh {i}", ((Array)Of(jiggle, "Parts")!).Cast<object>().Select(p => new[] { Of(p, "Push"), Of(p, "SpinPush") }));
            }
            See($"a body {name}, its face", drives.Cast<ITuple>().Select(d => new[] { d[1], d[2] }));
            See($"a body {name}, its moans", moans.Cast<ITuple>().Select(m => new[] { m[2], m[3] }));
        }
        Go("taking more and more", 1, i => i / 240f);
        Go("taking a sudden one", .6f, i => i is > 60 and < 120 ? 1 : .1f);
        Go("set to stay still", 0, i => .8f);
        Go("set past all of it", 2.5f, i => .5f);
        Go("with next to nothing", 1, i => .02f);
        // (a soft shaft isn't swung by the trembling)
        Go("trembling", 1, i => .5f);
        Check(Trembled(), "it's known who trembles with a toy");
    }
    private static bool Trembled() => ((IDictionary)Kept("toyTrembleAt")!).Contains(me);

    // ---- an item of their own

    private static void Own() {
        for(var i = 0; i < 2; i++) {
            NextFrame();
            Ask("ShakeOwnItem", me, new HashSet<string> { "a_charm", "j_kosi" }, .9f);   // (the body's own isn't)
            var (charm, hips) = (Bone("a_charm"), Bone("j_kosi"));
            See($"an item of their own, shaken {i}", new[] { charm, hips }.SelectMany(b => new[] { b.Translation.X, b.Translation.Y, b.Translation.Z }));
        }
    }

    // ---- a sudden buzz, then left to settle at 60 frames a second

    private static void Jiggle() {
        var place = Room<nint>(1);
        *place = (nint)Room<CameraManager>(1);   // (no camera)
        Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
        ((IDictionary)Kept(Shakes)!).Clear();
        ((IDictionary)h.Get("jiggles.jiggleRuns")!).Clear();
        var (belly, jiggle) = (Step("belly"), Step("jiggle"));
        var buzz = RunOf(.8f);
        Headless.Set(buzz, "Shake", 1f);
        h.Call("bellies.BellyFillAdd", h.Settings);
        for(var i = 0; i <= 120; i++) {
            NextFrame();
            if(i == 1) Ask("ToyReact", buzz, 1000d);   // (the first frame gives the springs their rest)
            if(i == 30) h.Call("bellies.BellyFillEmpty");
            belly();
            jiggle();
            if(i is not (0 or 1 or 2 or 4 or 6 or 12 or 30 or 60 or 120)) continue;
            var scale = Bone("j_sebo_a").Scale;
            See($"jiggle after a buzz, frame {i}", new[] { "j_mune_l", "j_mune_r", "j_kosi", "j_kao" }.SelectMany(name => {
                var q = Bone(name).Rotation;
                return new[] { q.X, q.Y, q.Z, q.W };
            }).Concat([scale.X, scale.Y, scale.Z]));
        }
    }

    // ---- one that fails, and a skin that's gone

    private static void Fails() {
        const string Points = "<leashPoints>P";   // (of what's posed before the jiggle only the plug asks for them)
        var was = Kept(Points)!;
        var before = h.Errors.Count(ToyError);
        var (pose, clamps) = (Step("remote toys: pose"), Step("remote clamps"));
        void Give(object? points) => Headless.Field(h.Get("toysOnBodies")!.GetType(), Points)!.SetValue(h.Get("toysOnBodies"), points);
        string Go(object? points) {
            NextFrame();
            Buzzing(RunOf(.5f, (Vibe, Gear()), (Plug, Gear()), (Ring, Gear()), (Clamps, Gear())));
            Give(points);
            pose();
            Give(was);
            clamps();
            return string.Concat(toys.Select(t => t.Posed ? 'x' : '-'));
        }
        ((IDictionary)Kept(Shakes)!).Clear();
        var shown = Go(null);
        Check(shown == "x-xx" && ((IDictionary)Kept(Shakes)!).Contains(me), "a plug that fails: the others are posed, and felt", shown);
        shown = Go(was);
        Check(shown == "x-xx", "...and it's left out for a while", shown);
        var said = h.Errors.Where(ToyError).Skip(before).ToArray();
        Check(said is [var one] && one.Contains("plug"), "...said once", string.Join("; ", said));
        madeToFail = said.FirstOrDefault();
    }
    private static string? madeToFail;

    // Headless joins the log arguments with " | ". A source path in a stack trace can contain "toy" too.
    private static bool ToyError(string error) => error.Split(" | ").Any(arg => arg.Split('\n', 2)[0].Contains("toy"));

    private static void Forgets() {
        string[] from = ["ringSkins", "toyNippleRest"];
        bool Any() => from.Any(f => ((IDictionary)Kept(f)!).Contains(me));
        Check(from.All(f => ((IDictionary)Kept(f)!).Contains(me)), "what's made from their skin is kept");
        Headless.Dll.GetType("GrabbySlappy.SkinLibrary")!.GetMethod("SayDropped", Headless.Any)!.Invoke(null, [me]);
        Check(!Any(), "...and goes with it");
    }

    private static void RemoteFrames() {
        h["DpsOn"] = true;
        h["RemoteToyHands"] = false;
        h["remoteSession"] = Headless.New("RemoteSession", ("Target", me));
        h["remoteMaster"] = .75f;
        object Update() {
            h.Call("toyRemote.UpdateRemoteToys", true, (Action<string>)(_ => { }));
            return ((Array)h.Get("toyRuns")!).GetValue(0)!;
        }
        var first = Update();
        using((IDisposable)h.Call("toyRemote.ReadRuns", true)!) {
            h["remoteSession"] = null;
            h["remoteToyPreview"] = true;
            h["RemoteToys"] = new[] { Headless.New("RemoteToyGear"), Gear(), Gear(), Gear() };
            Update();
            Update();
            Check((bool)Of(first, "Active")! && ((float[])Of(first, "Felt")!)[Vibe] == .75f, "a bone update still reading the buzz keeps it through two previews");
        }
        var preview = Update();
        Check(first == preview && !(bool)Of(preview, "Active")! && (float)Of(preview, "Most")! == 0 && ((float[])Of(preview, "Felt")!).All(f => f == 0),
            "once returned, the same run previews other toys without the old buzz");
    }

    private static void WornFiles() {
        var read = Task.FromResult(new HashSet<string>());
        var late = new TaskCompletionSource<HashSet<string>>();
        for(var i = 0; i < 64; i++) h.Call("toyRemote.KeepItemBones", i.ToString(), i == 1 ? late.Task : read);
        h.Call("toyRemote.BonesForFile", "0");
        h.Call("toyRemote.KeepItemBones", "64", read);
        late.SetResult(new());
        var kept = (IDictionary)h.Get("ownItemBones")!;
        Check(kept.Count == 64 && kept.Contains("0") && !kept.Contains("1") && kept.Contains("64"), "only the least recently used model goes, even if its read finishes late");
    }

    private static hkQsTransformf Bone(string name) { for(var i = 0; i < Body.Pose->Skeleton->Bones.Length; i++) if(Body.Pose->Skeleton->Bones[i].Name.String == name) return Body.Pose->ModelPose[i]; throw new KeyNotFoundException(name); }
}
