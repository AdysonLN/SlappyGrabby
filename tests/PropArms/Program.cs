using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using Framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using RenderSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy.Tests;

// An arm with something in its hand, as it's drawn: taken, carried, to the lips and back, tipped, broken off halfway, poured, thrown, held to
// somebody else - and the head that goes with it. The built dll outside the game (tests/Contracts/Headless.cs), two made-up people whose chest
// and head move all the while. numbers.bin was written by the build before APE worked these arms out (dad697b2), four frames of each second.
// (Not "ash tapped", "poured", "cut", "held out" and "fed, a glass": those since what was made up for no longer counted as missing too.)
//   dotnet run                                         today's Debug build against numbers.bin
//   dotnet run -- record <dll> <file> <fps> [<case>]   every frame there is of a build
//   dotnet run -- against <old> <new>                  two of those, bone by bone
//   dotnet run -- write <dll>                          numbers.bin anew: only for a new case, never to make this pass
internal static unsafe class Program {
    private const float Degrees = 180 / MathF.PI;
    private static readonly Vector3 Stood = new(100, 5, 80);
    private static Headless h = null!;
    private static IPlayerCharacter mine = null!, theirs = null!;
    private static nint me, pal;
    private static FFXIVClientStructs.Havok.Animation.Rig.hkaPose* myPose, palPose;
    private static RenderSkeleton* mySkeleton, palSkeleton;
    private static int frame = 1000, failed;
    private static TimeSpan now = TimeSpan.FromSeconds(1000);
    private static float dt = 1 / 60f;
    private static double t;                               // (since the case began)
    private static bool moves, lens, spins;                // (spins: a ball on a finger, round by the time of the day)
    private static MethodInfo left = null!;

    private static void Check(bool right, string what, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private static string Here => Headless.Meta("Here");
    private static int Main(string[] args) {
        if(args is ["against", var a, var b]) return Against(a, b);
        Headless.Load(args is ["record" or "write", var other, ..] ? other : Path.Combine(Here, "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args);   // (Dalamud's types are there only from here on)
    }

    private static int Run(string[] args) {
        Start();
        if(args is ["record", _, var file, var fps, ..]) {
            using var all = new BinaryWriter(File.Create(file));
            foreach(var one in Cases()) if(args.Length < 5 || one.Name.Contains(args[4])) Record(one, int.Parse(fps), all, 1);
            Errors();
            return 0;
        }
        if(args is ["foods"]) { Foods(true); Errors(); return failed; }
        var numbers = Path.Combine(Here, "numbers.bin");
        using var kept = new MemoryStream();
        using(var to = new BinaryWriter(kept, System.Text.Encoding.UTF8, true)) foreach(var one in Cases()) if(Kept(one.Name)) Record(one, 60, to, 15, true);
        if(args is ["write", ..]) { using var on = new DeflateStream(File.Create(numbers), CompressionLevel.SmallestSize); on.Write(kept.ToArray()); return 0; }
        using var were = new MemoryStream();
        using(var from = new DeflateStream(File.OpenRead(numbers), CompressionMode.Decompress)) from.CopyTo(were);
        Compare(were.ToArray(), kept.ToArray(), true, (name, off) => Check(off.Fits || Tie(name) && off.FitsATie, $"{name}: as it was{(off.Fits ? "" : ", but for a moment on the way")}", off));
        Foods(false);
        Errors();
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
    /// <summary>Food held up for all to see, and given to somebody: the arm not wrung for it. (It was stood up straight: the elbow beside the shoulder,
    /// the forearm hanging from that, the wrist bent by 90 degrees. And what was made up for counted as missing too: it grew till the arm was straight,
    /// and its elbow went up and round.)</summary>
    private static void Foods(bool all) {
        dt = 1 / 60f;
        moves = true;
        mySkeleton->Transform.Scale = palSkeleton->Transform.Scale = new(1);
        var rigs = (IDictionary)Of(h.Its("propPack"), "rigs")!;
        var wrung = new List<string>();
        foreach(var type in rigs.Keys.Cast<string>().Where(k => rigs[k]!.GetType().GetProperty("Kind")!.GetValue(rigs[k]) is "food").Order()) foreach(var side in new[] { 0, 1 }) foreach(var use in new[] { "Present", "HandOver" }) {
            t = 0;
            for(var i = 0; i < 4; i++) Frame();
            var a = Taken(me, side, type);
            Taken(pal, 1, "rp_mic");
            for(var i = 0; i < 90; i++) Frame();
            Asks(a, use, who: use == "HandOver" ? pal : 0);
            float bent = 0, high = -1;
            for(var i = 0; i < 300; i++) {
                Frame();
                bent = MathF.Max(bent, Bent(myPose, side));
                high = MathF.Max(high, Raised(myPose, side));
            }
            var saw = $"{type}, {(side == 0 ? "left" : "right")}, {use}: wrist {bent:0}, elbow {high * 1000:0} mm from the shoulder's height";
            if(all) Console.WriteLine(saw);
            if(bent > (use == "Present" ? 55 : 75) || high > -.05f) wrung.Add(saw);
            Do("props.Clear");
            for(var i = 0; i < 120; i++) Frame();
            now += TimeSpan.FromSeconds(100);
            frame += 1000;
            Do("props.Forget", me);
            Do("props.Forget", pal);
        }
        foreach(var no in said) Console.WriteLine($"  {no}");
        Check(wrung.Count == 0 && said.Count == 0, "food shown and handed over: no arm is wrung for it", string.Join("; ", wrung));
        said.Clear();
    }
    /// <summary>How far the elbow's above the shoulder, m.</summary>
    private static float Raised(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* of, int side) => At(of, Bone(of, $"j_ude_b_{"lr"[side]}")).Y - At(of, Bone(of, $"j_ude_a_{"lr"[side]}")).Y;
    /// <summary>How far the hand's bent off the forearm, degrees.</summary>
    private static float Bent(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* of, int side) {
        int fore = Bone(of, $"j_ude_b_{"lr"[side]}"), hand = Bone(of, $"j_te_{"lr"[side]}");
        var rest = of->Skeleton->ReferencePose[hand];
        var along = Vector3.Normalize(new Vector3(rest.Translation.X, rest.Translation.Y, rest.Translation.Z));
        var straight = Turn(of, fore) * new Quaternion(rest.Rotation.X, rest.Rotation.Y, rest.Rotation.Z, rest.Rotation.W);
        var arm = Vector3.Transform(along, Turn(of, fore));
        return MathF.Acos(Math.Clamp(Vector3.Dot(arm, Vector3.Transform(Vector3.Transform(arm, Quaternion.Inverse(straight)), Turn(of, hand))), -1, 1)) * Degrees;
    }
    /// <summary>(All the sizes: only when two builds are held against each other.)</summary>
    private static bool Kept(string name) => !name.Contains(", size ") || name.EndsWith("right, size 1") || name.EndsWith("left, size 0.55");
    private static void Errors() { foreach(var e in h.Errors.Distinct().Take(8)) Check(e.Contains("[hook]"), "no error", e[..Math.Min(e.Length, 900)]); }

    // ---- by name, wherever it is

    private static object? Of(object on, string name) => (Headless.Field(on.GetType(), name) ?? throw new MissingFieldException(on.GetType().Name, name)).GetValue(on);
    private static (object? Gave, object?[] With) Do(string name, params object?[] args) {
        var dot = name.LastIndexOf('.');
        var on = dot < 0 ? h.Plugin : h.Get(name[..dot])!;
        var method = on.GetType().GetMethods(Headless.Any).Where(m => m.Name == name[(dot + 1)..] && m.GetParameters().Length >= args.Length && m.GetParameters().Skip(args.Length).All(p => p.HasDefaultValue)).MinBy(m => m.GetParameters().Length) ?? throw new MissingMethodException(name);
        object?[] with = [.. args, .. method.GetParameters().Skip(args.Length).Select(p => p.HasDefaultValue && p.DefaultValue is null && p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : p.DefaultValue)];
        try { return (method.Invoke(method.IsStatic ? null : on, with), with); }
        catch(TargetInvocationException ex) { throw new InvalidOperationException($"{name}: {ex.InnerException}", ex.InnerException); }
    }
    private static object Scene => h.Get("props.scene")!;
    private static object[] Items => ((IDictionary)h.Get("props.items")!).Values.Cast<object>().OrderBy(Id).ToArray();
    private static object P(object item) => Of(item, "P")!;
    private static long Id(object item) => (long)Of(P(item), "Id")!;
    private static T Tell<T>(string what, params object?[] with) {
        var method = Scene.GetType().GetMethods(Headless.Any).Single(m => m.Name == what && m.GetParameters().Length == with.Length);
        return (T)method.Invoke(Scene, with.Zip(method.GetParameters(), (w, p) => p.ParameterType.IsEnum ? Enum.ToObject(p.ParameterType, w!) : w is nint n ? (long)n : w).ToArray())!;
    }
    private static object Taken(nint who, int side, string type, float fill = 1) {
        var (item, with) = Do("props.Equip", who, side, type, fill, null, (nint)0);
        return item ?? throw new InvalidOperationException($"{type}: {with[4]}");
    }
    private static object Down(object item, Vector3 at) { Tell<object>("Put", Id(item), Stood + at * mySkeleton->Transform.Scale.Y, .4f); return item; }
    private static void Has(object item, string field, object value) => Headless.Set(P(item), field, value);
    private static void Asks(object item, string use, object? with = null, bool hold = false, bool fast = false, long who = 0) {
        var request = Headless.Dll.GetType("SlappyProps.Request")!.GetConstructors().MaxBy(c => c.GetParameters().Length)!;
        var asks = request.Invoke(request.GetParameters().Select(p => p.Name switch {
            "Actor" => (object?)Of(P(item), "Owner"), "Item" => Id(item), "Action" => Enum.Parse(Headless.Dll.GetType("SlappyProps.Use")!, use), "Target" => with == null ? 0L : Id(with), "Hold" => hold, "Fast" => fast, "Interviewee" => who, "Sure" => use == "Present",   // (held out for show: only what an older version says of a pair now)
            _ => p.HasDefaultValue && !(p.DefaultValue is null && p.ParameterType.IsValueType) ? p.DefaultValue : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null }).ToArray());
        if(!Tell<bool>("Start", asks)) said.Add($"{use} of {Of(P(item), "Type")}: {Of(Scene, "Reason")}");
    }
    private static void Stops(object item) => Tell<bool>("Stop", (long)Of(P(item), "Owner")!, Id(item));
    private static readonly SortedSet<string> said = [];

    // ---- frames

    private static readonly FieldInfo time = typeof(Stopwatch).GetField("_elapsed", Headless.Any)!;
    private static Action pose = null!, hands = null!, heads = null!, ui = null!;
    private static Action Step(string name) {
        var dot = name.LastIndexOf('.');
        var on = h.Get(name[..dot])!;
        return on.GetType().GetMethod(name[(dot + 1)..], Headless.Any)!.CreateDelegate<Action>(on);
    }

    private static int Bone(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* of, string name) {
        for(var i = 0; i < of->Skeleton->Bones.Length; i++) if(Marshal.PtrToStringUTF8(*(nint*)&of->Skeleton->Bones.Data[i].Name) == name) return i;
        throw new ArgumentException(name);
    }
    private static Vector3 At(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* of, int bone) { var b = of->ModelPose[bone].Translation; return new(b.X, b.Y, b.Z); }
    private static Quaternion Turn(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* of, int bone) { var b = of->ModelPose[bone].Rotation; return new(b.X, b.Y, b.Z, b.W); }
    /// <summary>A bone turned where it is, all that hangs on it along.</summary>
    private static void Turned(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* of, string name, Quaternion by) {
        var root = Bone(of, name);
        var about = At(of, root);
        for(var i = root; i < of->ModelPose.Length; i++) {
            var up = i;
            while(up >= 0 && up != root) up = of->Skeleton->ParentIndices[up];
            if(up != root) continue;
            var (at, turn) = (about + Vector3.Transform(At(of, i) - about, by), Quaternion.Normalize(by * Turn(of, i)));
            ref var b = ref of->ModelPose.Data[i];
            (b.Translation.X, b.Translation.Y, b.Translation.Z, b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W) = (at.X, at.Y, at.Z, turn.X, turn.Y, turn.Z, turn.W);
        }
    }
    private static float S(double a) => (float)Math.Sin(a);
    private static void Stands(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* of, double t) {
        Body.Pose = of;
        // (each has the pose of the rig there is: the same one for both)
        Body.Stand();
        if(!moves) return;
        Turned(of, "j_sebo_a", Quaternion.CreateFromYawPitchRoll(.12f * S(1.1 * t), .07f * S(1.7 * t), .05f * S(.9 * t)));
        Turned(of, "j_kao", Quaternion.CreateFromYawPitchRoll(.25f * S(.8 * t), .10f * S(1.3 * t), .06f * S(2.1 * t)));
    }

    private static void Frame() {
        h["renderFrame"] = ++frame;
        h["lastDt"] = dt;
        now += TimeSpan.FromSeconds(dt);
        t += dt;
        time.SetValue(h.Get("clock"), now.Ticks * (Stopwatch.Frequency / TimeSpan.TicksPerSecond));
        Stands(palPose, t * 1.13 + 2);
        Stands(myPose, t);
        ((IDictionary)h.Get("handsPosedNow")!).Clear();
        Glances();
        pose();
        heads();
        hands();
        h.Call("armsAhead.PreparePlacedArms|PreparePlacedArms");
        ui();
        Glances();
        // (what's worked out beside the frames is there by the next one: the same each time)
        if(((string[])left.Invoke(null, [TimeSpan.FromSeconds(60)])!).Length > 0) throw new TimeoutException("still at work");
    }

    // (how long they look at something is told in the computer's own time: counted in this one's here, or it's another one each run)
    private static readonly Dictionary<nint, double> looks = [];
    private static void Glances() {
        var lookTo = (Dictionary<nint, (Vector3 At, long Until)>)h.Get("propFaces.Heads.lookTo")!;
        foreach(var who in lookTo.Keys.ToArray()) {
            var (at, until) = lookTo[who];
            if(until is not (0 or long.MaxValue)) looks[who] = t + Math.Round((until - Environment.TickCount64) / 50.0) / 20;
            lookTo[who] = (at, t <= looks[who] ? long.MaxValue : 0);
        }
    }

    [UnmanagedCallersOnly] private static nint Nothing(nint a, nint b, nint c, nint d) => 0;

    private static void Start() {
        h = Headless.Start();
        ((Stopwatch)h.Get("clock")!).Reset();
        left = Headless.Dll.GetType("GrabbySlappy.Background")!.GetMethod("Left", Headless.Any)!;
        var place = (nint*)NativeMemory.AllocZeroed(16);
        *place = (nint)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
        var camera = (Camera*)NativeMemory.AllocZeroed((nuint)sizeof(Camera));
        CameraManager.Instance()->Cameras[0] = camera;
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position = Stood + new Vector3(0, 2.2f, -3.5f);
        var game = NativeMemory.AllocZeroed(0x40000);
        Headless.Asked(typeof(Framework), "Instance", (nint)game);
        ((Framework*)game)->BGCollisionModule = (BGCollisionModule*)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(BGCollisionModule), "RaycastMaterialFilter", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint>)&Nothing);
        var there = Stood + new Vector3(0, 0, .8f);
        (mine, theirs) = (Headless.Someone("Testa Probe", 0, Stood), Headless.Someone("Proba Secunda", 2, there));
        (me, pal) = (mine.Address, theirs.Address);
        Headless.Around(mine, theirs);
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        Headless.Answer("ICondition.Item", _ => false);
        Body.Give(pal, there);
        palPose = Body.Pose;
        palSkeleton = Body.Skeleton;
        palSkeleton->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        Body.Give(me, Stood);
        myPose = Body.Pose;
        mySkeleton = Body.Skeleton;
        using(var zip = ZipFile.OpenRead(Path.Combine(Path.GetDirectoryName(Headless.Dll.Location)!, "GrabbySlappy.RpProps.zip"))) zip.GetEntry("catalog.json")!.ExtractToFile(Path.Combine(h.Folder, "catalog.json"), true);
        Headless.Set(h.Its("propPack"), "rigs", Headless.Dll.GetType("SlappyProps.PropRig")!.GetMethod("Load", Headless.Any)!.Invoke(null, [Path.Combine(h.Folder, "catalog.json")]));
        (pose, ui, hands, heads) = (Step("propsFrame.Pose"), Step("propsFrame.Update"), Step("propHands.RecordRpHands"), Step("propHands.RecordRpHeads"));
        var remote = Headless.New("RemotePlayer", ("Uid", "TESTAPAL22"), ("Owner", pal));
        ((IDictionary)h.Get("remotes")!)["TESTAPAL22"] = remote;
        Headless.Set(h.Get("propsFrame")!, "heads", Activator.CreateInstance(Headless.Kind("PropsFrame+HeadsOf") ?? Headless.Dll.GetType("GrabbySlappy.PropsFrame+HeadsOf")!, Headless.Any, null, [(Func<nint, bool>)(_ => false), (Func<nint, bool>)(_ => lens)], null)!);
        // (what a hand does by itself goes by the time of the day: left out)
        h["RpLife"] = 0f;
    }

    // ---- the cases: what's done when, s

    private sealed record Case(string Name, float Long, float Scale, bool Moves, Action Begins, params (float At, Action Do)[] Then);

    private static IEnumerable<Case> Cases() {
        object a = null!, b = null!, c = null!;
        // how one's held, taken and put away: every kind of hold, both hands
        foreach(var type in new[] { "rp_cigarette", "rp_cigar", "rp_vape", "rp_wine", "rp_martini", "rp_coupe", "rp_bottle", "rp_champagne", "rp_can_cola", "rp_mug", "rp_teacup", "rp_iced", "rp_teapot", "rp_shaker", "rp_mic", "rp_newscam",
            "rp_lighter", "rp_pack", "rp_six_amber", "rp_pizzabox", "rp_matchbox", "rp_match", "rp_spoon", "rp_burger", "rp_pizza", "rp_fry", "rp_popcorn", "rp_pistol", "rp_dumbbell", "rp_fan", "rp_towel", "rp_bubbles", "rp_basketball", "rp_dart", "rp_lolly", "rp_apple" })
            foreach(var side in new[] { 0, 1 })
                yield return new($"held, {type}, {(side == 0 ? "right" : "left")}", 2.6f, side == 0 ? 1 : .8f, true, () => a = Taken(me, side, type), (1.8f, () => Do("props.LetGo", Id(a))));
        foreach(var scale in new[] { .55f, 1, 1.35f }) foreach(var side in new[] { 0, 1 }) {
            var who = $"{(side == 0 ? "right" : "left")}, size {scale}";
            Case Has(string name, float lasts, Action begins, params (float, Action)[] then) => new($"{name}, {who}", lasts, scale, true, begins, then);
            // to the lips and back
            foreach(var type in new[] { "rp_wine", "rp_iced", "rp_mug", "rp_beer_amber" }) {
                yield return Has($"sip, {type}", 6, () => { a = Taken(me, side, type); Program.Has(a, "Uncapped", true); }, (1.2f, () => Asks(a, "Sip")));
                yield return Has($"sip broken off, {type}", 4, () => { a = Taken(me, side, type); Program.Has(a, "Uncapped", true); }, (1.2f, () => Asks(a, "Sip")), (1.7f, () => Stops(a)));
            }
            yield return Has("emptied, rp_rocks", 9, () => a = Taken(me, side, "rp_rocks", .6f), (1.2f, () => Asks(a, "Finish")));
            yield return Has("from a can", 7, () => a = Taken(me, side, "rp_can_cola"), (1.2f, () => Asks(a, "Uncap")), (3.6f, () => Asks(a, "Sip")));
            yield return Has("sip off a table", 7, () => a = Down(Taken(me, -1, "rp_wine"), new(side == 0 ? -.25f : .25f, .85f, .45f)), (.2f, () => Tell<bool>("PickUp", me, Id(a), side == 0 ? 1 : 0)), (1.4f, () => Asks(a, "Sip")), (5.4f, () => Tell<bool>("Place", me, Id(a), Stood + scale * new Vector3(side == 0 ? -.3f : .3f, .85f, .4f), .3f)));
            yield return Has("a drag", 6, () => { a = Taken(me, side, "rp_cigarette"); Tell<bool>("SetLit", me, Id(a), true); }, (1.2f, () => Asks(a, "Puff")));
            yield return Has("a drag broken off", 4, () => { a = Taken(me, side, "rp_cigar"); Program.Has(a, "Cut", true); Tell<bool>("SetLit", me, Id(a), true); }, (1.2f, () => Asks(a, "Puff")), (1.8f, () => Stops(a)));
            yield return Has("vape", 5.5f, () => a = Taken(me, side, "rp_vape"), (1.2f, () => Asks(a, "Puff")));
            yield return Has("lit, and to the lips", 9, () => { a = Taken(me, side, "rp_cigarette"); b = Taken(me, 1 - side, "rp_lighter"); }, (1.4f, () => Asks(a, "LightUp", b)), (6.2f, () => Asks(a, Convert.ToBoolean(Of(P(a), "Mouth")) ? "TakeOut" : "ToLips")));
            yield return Has("ash tapped, put out", 7, () => { a = Taken(me, side, "rp_cigarette"); Tell<bool>("SetLit", me, Id(a), true); b = Down(Taken(me, -1, "rp_ashtray"), new(side == 0 ? -.2f : .2f, .8f, .45f)); }, (1.2f, () => Asks(a, "Tap", b)), (3.8f, () => Asks(a, "StubOut", b)));
            yield return Has("bitten", 5, () => a = Taken(me, side, "rp_burger"), (1.2f, () => Asks(a, "Bite")));
            // the head: on something that goes round them, on the lens of a phone while they drink
            yield return Has("looked at, round behind", 6, () => a = Taken(me, side, "rp_mug"), Looks(.5f, side == 0 ? 1 : -1, scale));
            yield return Has("sip, turned to a lens", 6, () => a = Taken(me, side, "rp_wine"), (1.2f, () => Asks(a, "Sip")), (1.6f, () => lens = true), (3.4f, () => lens = false), (4.2f, () => lens = true), (4.5f, () => lens = false));
            // from here to there
            yield return Has("poured", 7, () => { a = Taken(me, side, "rp_sake"); b = Down(Taken(me, -1, "rp_rocks", .1f), new(side == 0 ? -.1f : .1f, .8f, .5f)); }, (1.2f, () => Asks(a, "Pour", b)));
            yield return Has("poured, broken off", 4.5f, () => { a = Taken(me, side, "rp_whiskey"); b = Taken(me, 1 - side, "rp_rocks", .1f); Program.Has(a, "Uncapped", true); }, (1.2f, () => Asks(a, "Pour", b)), (2.1f, () => Stops(a)));
            yield return Has("out of a pack", 6, () => { a = Taken(me, 1 - side, "rp_pack"); b = Taken(me, side, "rp_cigarette"); }, (1f, () => { Tell<bool>("Tuck", Id(b), Id(a)); Asks(b, "TakeOne", a); }));
            yield return Has("a match struck", 6, () => { a = Taken(me, side, "rp_match"); b = Taken(me, 1 - side, "rp_matchbox"); }, (1.3f, () => Asks(a, "Strike", b)), (4, () => Asks(a, "ShakeOut")));
            yield return Has("cut", 5, () => { a = Taken(me, side, "rp_cigar"); b = Taken(me, 1 - side, "rp_cutter"); }, (1.3f, () => Asks(a, "Snip", b)));
            yield return Has("shaken", 5, () => a = Taken(me, side, "rp_shaker"), (1.2f, () => Asks(a, "Shake")));
            yield return Has("stirred", 6, () => { a = Taken(me, side, "rp_spoon"); b = Down(Taken(me, -1, "rp_rocks"), new(side == 0 ? -.15f : .15f, .8f, .45f)); }, (1.2f, () => Asks(a, "Stir", b)));
            yield return Has("held out", 4, () => a = Taken(me, side, "rp_pizzabox"), (1.2f, () => Asks(a, "Present")));
            yield return Has("put down, had again", 5, () => a = Taken(me, side, "rp_mug"), (1.2f, () => Tell<bool>("Place", me, Id(a), Stood + scale * new Vector3(side == 0 ? -.35f : .35f, .8f, .4f), .8f)), (3, () => Tell<bool>("PickUp", me, Id(a), side == 0 ? 1 : 0)));
            yield return Has("over to the other hand", 3.5f, () => a = Taken(me, side, "rp_wine"), (1.4f, () => Tell<bool>("ToHand", me, Id(a), side == 0 ? 0 : 1)));
            // sport
            foreach(var use in new[] { "Curl", "Press" }) yield return Has($"dumbbell, {use}", 6, () => a = Taken(me, side, "rp_dumbbell"), (1.2f, () => Asks(a, use, hold: true)), (4.3f, () => Stops(a)));
            yield return Has("fanned", 5, () => a = Taken(me, side, "rp_fan"), (1.2f, () => Asks(a, "Fan", hold: true)), (3.4f, () => Stops(a)));
            foreach(var use in new[] { "Wipe", "Sling", "Scarf" }) yield return Has($"towel, {use}", 6, () => a = Taken(me, side, "rp_towel"), (1.2f, () => Asks(a, use)), (4.4f, () => { if(Convert.ToSingle(Of(P(a), "Worn")) > 0) Asks(a, "TakeOff"); }));
            foreach(var use in new[] { "Dribble", "Juggle" }) yield return Has($"ball, {use}", 5, () => a = Taken(me, side, "rp_basketball"), (1.2f, () => Asks(a, use, hold: true)), (3.6f, () => Stops(a)));
            yield return Has("bubbles", 5, () => a = Taken(me, side, "rp_bubbles"), (1.2f, () => Asks(a, "Blow", hold: true)), (3.6f, () => Stops(a)));
            foreach(var (type, many) in new[] { ("rp_dumbbell", 3), ("rp_fan", 3), ("rp_towel", 3), ("rp_pistol", 4), ("rp_cigarette", 4), ("rp_basketball", 3), ("rp_wine", 2) })
                yield return Has($"other ways, {type}", 1.2f + many * 1.1f, () => a = Taken(me, side, type), Enumerable.Range(1, many).Select(i => (.1f + i * 1.1f, (Action)(() => Tell<bool>("SetPose", me, Id(a), i % many)))).ToArray());
            // thrown: back, and off
            foreach(var type in new[] { "rp_dart", "rp_basketball", "rp_bottle" }) yield return Has($"thrown, {type}", 3.6f, () => a = Taken(me, side, type), Winds(1.2f, () => a));
            // to somebody else's lips
            yield return Has("fed, a glass", 8, () => { a = Taken(me, side, "rp_wine"); Taken(pal, 1, "rp_mic"); }, (1.2f, () => { if(!Tell<bool>("Feed", me, Id(a), pal, false, true)) said.Add($"fed: {Of(Scene, "Reason")}"); }), (3, () => Tell<bool>("TakesIt", Id(a), pal)), (6.5f, () => Stops(a)));
            yield return Has("handed over", 5, () => { a = Taken(me, side, "rp_mug"); Taken(pal, 1, "rp_mic"); }, (1.2f, () => Asks(a, "HandOver", who: pal)));
        }
        // turned by hand, a good way
        foreach(var type in new[] { "rp_wine", "rp_cigarette" }) yield return new($"turned round by hand, {type}", 5, 1, true, () => { a = Taken(me, 0, type); }, Enumerable.Range(0, 30).Select(i => (1.2f + i * .1f, (Action)(() => Edits(type, i)))).Append((4.6f, () => h["RpEdits"] = null)).ToArray());
        _ = (b, c);
    }

    /// <summary>A spot that goes round them, then two they look at one after the other, then none.</summary>
    private static (float, Action)[] Looks(float from, int way, float scale) => Enumerable.Range(0, 300).Select(i => (from + i / 60f, (Action)(() => {
        var s = i / 60f;
        var at = s < 3 ? new Vector3(way * S(1.1 * s), 1.1f + .5f * S(2.3 * s), S(1.1 * s + Math.PI / 2)) : s < 3.6f ? new Vector3(way * .7f, 1.6f, .8f) : new Vector3(way * -.9f, .7f, .5f);
        Do("propFaces.Heads.LookAt", me, Stood + scale * at, s < 4.4f ? 1000f : -1);
    }))).ToArray();

    /// <summary>Wound up and let fly, as an aim has it: a frame at a time.</summary>
    private static (float, Action)[] Winds(float from, Func<object> what) => Enumerable.Range(0, 260).Select(i => (from + i / 120f, (Action)(() => {
        var item = what();
        if(!Items.Contains(item)) return;
        var s = i / 120f;
        if(s < .7f) Tell<object?>("Wind", Id(item), Math.Clamp(s / .5f, .01f, 1), .3f * S(3 * s), .2f);
        else if(s < 1.5f) Tell<object?>("Swing", Id(item), s - .7f);
        else Tell<object?>("Wind", Id(item), 0f, 0f, 0f);
    }))).ToArray();

    private static void Edits(string type, int i) {
        var turn = Quaternion.CreateFromYawPitchRoll(.25f * S(.17 * i), .25f * S(.13 * i + 1), .2f * S(.21 * i + 2));
        float[] values = [.06f * S(.2 * i), .06f * S(.2 * i + 1), .06f * S(.2 * i + 2), turn.X, turn.Y, turn.Z, turn.W, 0, 0, 0, .2f * S(.15 * i)];
        if(h.Settings.GetType().GetField("RpEdits")!.GetValue(h.Settings) is not Dictionary<string, float[]> kept) h["RpEdits"] = kept = [];
        var key = (string)Headless.Dll.GetTypes().Where(x => x.Namespace == "GrabbySlappy").SelectMany(x => x.GetMethods(Headless.Any)).First(m => m.Name == "RpHoldType").Invoke(null, [P(Items[0])])!;
        kept[$"{key}:0"] = values;
    }

    // ---- what there was to see

    private static readonly string[] Seen = ["shoulder", "elbow", "wrist", "thumb", "index", "middle", "ring", "little"];
    private static readonly string[] Names = ["j_ude_a", "j_ude_b", "j_te", "j_oya_b", "j_hito_b", "j_naka_b", "j_kusu_b", "j_ko_b"];
    private const int PerArm = 8 * 3 + 4, PerFrame = 2 * PerArm + 7 + 8;       // (two arms, the head, two things)

    private static void Record(Case one, int fps, BinaryWriter to, int each, bool small = false) {
        dt = 1f / fps;
        t = 0;
        moves = one.Moves;
        mySkeleton->Transform.Scale = palSkeleton->Transform.Scale = new(one.Scale);
        for(var i = 0; i < 4; i++) Frame();
        t = 0;
        spins = one.Name.Contains("other ways, rp_basketball");
        one.Begins();
        // (how long a drag is, how it's breathed out: drawn by lot, the same each time)
        Headless.Set(Scene, "Chances", new Random(7));
        var next = 0;
        var frames = new List<float[]>();
        for(var i = 0; t < one.Long; i++) {
            while(next < one.Then.Length && one.Then[next].At <= t) one.Then[next++].Do();
            Frame();
            if(i % each == 0) frames.Add(See());
        }
        lens = false;
        Do("props.Clear");
        ((IDictionary)Of(h.Get("looseModels")!, "loose")!).Clear();
        h["RpEdits"] = null;
        // (nothing of it left for the next one)
        for(var i = 0; i < 3 * fps && ((IDictionary)h.Get("propHands.rpArms")!).Count > 0; i++) Frame();
        now += TimeSpan.FromSeconds(100);
        frame += 1000;
        Do("props.Forget", me);
        Do("props.Forget", pal);
        to.Write($"{one.Name}, {fps} fps");
        to.Write(frames.Count);
        foreach(var f in frames) for(var i = 0; i < f.Length; i++) if(small) to.Write((short)Math.Clamp(MathF.Round(f[i] * Fine(i)), short.MinValue, short.MaxValue)); else to.Write(f[i]);
        foreach(var no in said) Console.WriteLine($"  {one.Name}: {no}");
        said.Clear();
    }

    // (a twentieth of a millimetre, a two hundredth of a degree: enough to hold against a millimetre and a quarter of a degree)
    private static float Fine(int i) => i is >= PerArm - 4 and < PerArm or >= 2 * PerArm - 4 and < 2 * PerArm or >= 2 * PerArm + 3 and < 2 * PerArm + 7 ? 32767 : 20000;

    private static int[][]? bones;
    private static int head;
    private static float[] See() {
        bones ??= new[] { "r", "l" }.Select(s => Names.Select(n => Bone(myPose, $"{n}_{s}")).ToArray()).ToArray();
        if(head == 0) head = Bone(myPose, "j_kao");
        var to = new float[PerFrame];
        var n = 0;
        void Put(Vector3 v) { (to[n], to[n + 1], to[n + 2]) = (v.X, v.Y, v.Z); n += 3; }
        void Way(Quaternion q) { (to[n], to[n + 1], to[n + 2], to[n + 3]) = (q.X, q.Y, q.Z, q.W); n += 4; }
        var size = mySkeleton->Transform.Scale.Y;
        foreach(var arm in bones) { foreach(var b in arm) Put(At(myPose, b) * size); Way(Turn(myPose, arm[2])); }
        Put(At(myPose, head) * size);
        Way(Turn(myPose, head));
        foreach(var item in Items.Take(2)) { Put((Vector3)Of(item, "DrawnAt")! - Stood); to[n++] = spins ? 0 : (float)Of(item, "There")!; }
        return to;
    }

    // ---- one against the other

    private sealed class Off {
        internal float Hand, Elbow, Turned, Tips, Head, Look, Thing, When, HandStep, ElbowStep;
        internal bool Whole = true, Ends = true;           // (Ends: the hand and what's in it the same again by the last half second)
        internal float Astray;                             // (so much of the time not within them)
        // (the hand to 1 mm and a quarter of a degree, the elbow and the shoulder to 2 mm)
        internal bool Fits => Whole && HandFits && Elbow <= 2 && Head <= .5f && Look <= .1f;
        internal bool HandFits => Hand <= 1 && Turned <= .25f && Tips <= 1 && Thing <= 1;
        internal bool FitsATie => Whole && Ends && Astray <= .5f && Hand <= 130 && Elbow <= 130 && Head <= .5f && Look <= .1f;
        public override string ToString() => $"{(Whole ? "" : "NOT AS LONG ")}wrist {Hand:0.00} mm {Turned:0.00} deg at {When:0.00}, tips {Tips:0.00} mm, elbow {Elbow:0.00} mm, head {Head:0.00} mm {Look:0.00} deg, the thing {Thing:0.00} mm; most a frame: wrist {HandStep:0.0} mm, elbow {ElbowStep:0.0} mm more than it was";
    }
    // (two arms as easy as each other: a millionth of an arm's length more or less, the build before APE too takes the other of them on the way, and
    // comes to the same place. Those only have to be there in the end, and not another way for long.)
    private static readonly string[] Ties = ["ash tapped, put out", "stirred", "poured", "handed over", "sip off a table"];
    private static bool Tie(string name) => Ties.Any(t => name.StartsWith(t + ",", StringComparison.Ordinal));
    private static float Apart(ReadOnlySpan<float> a, ReadOnlySpan<float> b) => 1000 * Vector3.Distance(new(a), new(b));
    private static float Between(ReadOnlySpan<float> a, ReadOnlySpan<float> b) {
        var d = Quaternion.Normalize(Quaternion.Normalize(new(a[0], a[1], a[2], a[3])) * Quaternion.Inverse(Quaternion.Normalize(new(b[0], b[1], b[2], b[3]))));
        return 2 * MathF.Atan2(new Vector3(d.X, d.Y, d.Z).Length(), MathF.Abs(d.W)) * Degrees;
    }
    private static void Compare(byte[] was, byte[] now, bool small, Action<string, Off> say) {
        using var a = new BinaryReader(new MemoryStream(was));
        using var b = new BinaryReader(new MemoryStream(now));
        while(a.BaseStream.Position < was.Length) {
            var (name, of) = (a.ReadString(), b.BaseStream.Position < now.Length ? b.ReadString() : "nothing");
            if(name != of) { say($"{name} / {of}", new Off { Whole = false }); return; }
            var (n, m) = (a.ReadInt32(), b.ReadInt32());
            float[][] All(BinaryReader r, int many) => Enumerable.Range(0, many).Select(_ => { var f = new float[PerFrame]; for(var i = 0; i < f.Length; i++) f[i] = small ? r.ReadInt16() / Fine(i) : r.ReadSingle(); return f; }).ToArray();
            var (x, y) = (All(a, n), All(b, m));
            var off = new Off { Whole = n == m };
            var fps = small ? 4 : float.Parse(name[(name.LastIndexOf(", ") + 2)..^4]);
            var whole = off;
            var many = 0;
            for(var i = 0; i < Math.Min(n, m); i++) {
                off = new Off();
                for(var side = 0; side < 2; side++) {
                    ReadOnlySpan<float> p = x[i].AsSpan(side * PerArm), q = y[i].AsSpan(side * PerArm);
                    var wrist = Apart(p[6..], q[6..]);
                    off.Hand = MathF.Max(off.Hand, wrist);
                    off.Turned = MathF.Max(off.Turned, Between(p[24..], q[24..]));
                    off.Elbow = MathF.Max(off.Elbow, MathF.Max(Apart(p, q), Apart(p[3..], q[3..])));
                    for(var tip = 3; tip < 8; tip++) off.Tips = MathF.Max(off.Tips, Apart(p[(3 * tip)..], q[(3 * tip)..]));
                    if(i == 0) continue;
                    ReadOnlySpan<float> pw = x[i - 1].AsSpan(side * PerArm), qw = y[i - 1].AsSpan(side * PerArm);
                    whole.HandStep = MathF.Max(whole.HandStep, Apart(q[6..], qw[6..]) - Apart(p[6..], pw[6..]));
                    whole.ElbowStep = MathF.Max(whole.ElbowStep, Apart(q[3..], qw[3..]) - Apart(p[3..], pw[3..]));
                }
                off.Head = MathF.Max(off.Head, Apart(x[i].AsSpan(2 * PerArm), y[i].AsSpan(2 * PerArm)));
                off.Look = MathF.Max(off.Look, Between(x[i].AsSpan(2 * PerArm + 3), y[i].AsSpan(2 * PerArm + 3)));
                for(var one = 0; one < 2; one++) if(x[i][2 * PerArm + 10 + 4 * one] > .5f) off.Thing = MathF.Max(off.Thing, Apart(x[i].AsSpan(2 * PerArm + 7 + 4 * one), y[i].AsSpan(2 * PerArm + 7 + 4 * one)));
                if(!off.Fits) many++;
                if(!off.HandFits) whole.Ends &= i < n - fps / 2;
                if(off.Hand > whole.Hand) (whole.Hand, whole.When) = (off.Hand, i / fps);
                (whole.Turned, whole.Elbow, whole.Tips) = (MathF.Max(whole.Turned, off.Turned), MathF.Max(whole.Elbow, off.Elbow), MathF.Max(whole.Tips, off.Tips));
                (whole.Head, whole.Look, whole.Thing) = (MathF.Max(whole.Head, off.Head), MathF.Max(whole.Look, off.Look), MathF.Max(whole.Thing, off.Thing));
            }
            whole.Astray = many / (float)Math.Max(1, Math.Min(n, m));
            say(name, whole);
        }
    }
    private static int Against(string old, string of) {
        var all = new List<(string Name, Off Off)>();
        Compare(File.ReadAllBytes(old), File.ReadAllBytes(of), false, (name, off) => all.Add((name, off)));
        foreach(var (name, off) in all.Where(x => !x.Off.Fits).OrderByDescending(x => x.Off.Hand + x.Off.Elbow + x.Off.Turned).Take(60)) Console.WriteLine($"{name}: {off}");
        Console.WriteLine($"{all.Count(x => x.Off.Fits)} of {all.Count} within the limits; worst wrist {all.Max(x => x.Off.Hand):0.000} mm {all.Max(x => x.Off.Turned):0.000} deg, tips {all.Max(x => x.Off.Tips):0.000} mm, elbow {all.Max(x => x.Off.Elbow):0.000} mm, head {all.Max(x => x.Off.Head):0.000} mm {all.Max(x => x.Off.Look):0.000} deg, the thing {all.Max(x => x.Off.Thing):0.000} mm");
        return 0;
    }
}
