using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy.Tests;

// Hands on skin while a mouth moves their owner or who they're on: put on once, on the bodies as the mouth leaves them (source/Hands.cs LiveHands,
// Leaning.cs). A frame here is the hands' place in it, then the kiss's, as in source/Frame.cs, on people made up in tests/Leaning/Figure.cs, each with
// a patch of skin on the bone that's held. Drawn as left, or with some bones moved after us, as Customize+ does.
//   dotnet run                     today's Debug build
//   dotnet run -- show <dll> [fps] [scene's start]    the numbers of another one; with a scene: frame by frame
internal static unsafe class Program {
    private static int failed;
    private static Headless h = null!;
    private static readonly IPlayerCharacter Me = Headless.Someone("Testa Probe", 0, default), Pal = Headless.Someone("Proba Secunda", 2, default), Third = Headless.Someone("Terza Tester", 4, default);
    private static readonly Vector3 Here = new(10, 2, 5);
    private static readonly nint noCamera = (nint)NativeMemory.AllocZeroed(0x100);

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(args is ["show", var other, ..] ? other : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(string[] args) {
        Figure.Answers();
        Headless.Asked(typeof(CameraManager), "Instance", noCamera);
        Headless.Answer("IGameGui.WorldToScreen", args => { args[1] = Vector2.Zero; return true; });
        if(args is ["show", ..]) {
            foreach(var scene in Scenes()) if(args.Length < 4 || scene.Name.StartsWith(args[3], StringComparison.Ordinal)) Console.WriteLine($"{scene.Name}: {Play(scene, args.Length > 2 ? float.Parse(args[2], CultureInfo.InvariantCulture) : 60, args.Length > 3)}");
            return 0;
        }
        foreach(var fps in new[] { 30f, 60f, 144f })
            foreach(var scene in Scenes()) {
                var saw = Play(scene, fps);
                Check($"{scene.Name}, {fps} fps: on the skin", saw.Palm <= scene.Off, saw);
                if(scene.Mouth != Mouth.None) {
                    Check($"{scene.Name}, {fps} fps: the arms posed once, after the mouth", saw.Early == 0, saw);
                    Check($"{scene.Name}, {fps} fps: the lips stay on their spot", saw.Lips <= scene.Gap, saw);
                }
                Check($"{scene.Name}, {fps} fps: nothing jumps", saw.Step <= scene.Step, saw);
            }
        Check("no errors", h.Errors.IsEmpty, h.Errors.FirstOrDefault());
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }

    private enum Mouth { None, Lips, Skin, Lick, Bob }

    /// <param name="Holds">Whose hand (side) is on whose bone, and where on it (m, that one's model, them standing).</param>
    /// <param name="Mouth">What yours does, from half a second on till two and a half.</param>
    /// <param name="Sizes">You, them.</param>
    /// <param name="Changed">Bones moved after us, as Customize+ does.</param>
    /// <param name="Off">How far the palm may be from the skin's point (m), its own thickness in it.</param>
    /// <param name="Gap">...and the lips from theirs.</param>
    /// <param name="Step">How far anything may move in a sixtieth of a second (mm).</param>
    private sealed record Scene(string Name, (IPlayerCharacter Who, int Side, IPlayerCharacter On, string Bone, Vector3 At, Vector3 Faces)[] Holds, Mouth Mouth, (float, float) Sizes = default, bool Changed = false,
        float LetGo = 99, bool Legs = true, float Off = .017f, float Gap = .012f, float Step = 95, float Apart = .5f);

    private static IEnumerable<Scene> Scenes() {
        (IPlayerCharacter, int, IPlayerCharacter, string, Vector3, Vector3) Chest(IPlayerCharacter who, int side, IPlayerCharacter on) => (who, side, on, "j_sebo_c", new(side == 0 ? -.07f : .07f, 1.24f, .1f), Vector3.UnitZ);
        (IPlayerCharacter, int, IPlayerCharacter, string, Vector3, Vector3) Hip(IPlayerCharacter who, int side, IPlayerCharacter on) => (who, side, on, "j_kosi", new(side == 0 ? -.13f : .13f, .97f, .07f), Vector3.Normalize(new(side == 0 ? -.6f : .6f, 0, 1)));
        (IPlayerCharacter, int, IPlayerCharacter, string, Vector3, Vector3) Low(IPlayerCharacter who, int side, IPlayerCharacter on) => (who, side, on, side == 0 ? "j_asi_a_r" : "j_asi_a_l", new(side == 0 ? -.09f : .09f, .62f, .08f), Vector3.UnitZ);
        yield return new("no mouth, a hand on their chest", [Chest(Me, 0, Pal)], Mouth.None);
        yield return new("no mouth, a hand on their thigh", [Low(Me, 1, Pal)], Mouth.None);
        foreach(var (mouth, what) in new[] { (Mouth.Lips, "a kiss on the lips"), (Mouth.Skin, "a kiss on the chest"), (Mouth.Lick, "a lick"), (Mouth.Bob, "a bob") }) {
            var apart = mouth is Mouth.Lick or Mouth.Bob ? .55f : .42f;
            // (how near each gets, mm: some of it's out of an arm's or the back's reach - a kiss stood up keeps a hand off a thigh)
            var (lips, small, tall, thigh, chest, one, changed) = mouth switch {
                Mouth.Lips => ((4, 17), (4, 17), (4, 35), 260, 17, 17, 17), Mouth.Skin => ((6, 17), (285, 17), (15, 17), 175, 17, 17, 17),
                Mouth.Lick => ((23, 17), (190, 77), (300, 50), 100, 37, 50, 45), _ => ((63, 17), (21, 17), (63, 70), 17, 17, 35, 25) };
            Scene Make(string name, (IPlayerCharacter, int, IPlayerCharacter, string, Vector3, Vector3)[] holds, int off, int? gap = null) => new($"{what}, {name}", holds, mouth, Apart: apart, Off: off * .001f, Gap: (gap ?? lips.Item1) * .001f);
            yield return Make("no hands", [], 0);
            yield return Make("a hand on their chest", [Chest(Me, 0, Pal)], chest);
            yield return Make("both hands on their hips", [Hip(Me, 0, Pal), Hip(Me, 1, Pal)], lips.Item2);
            yield return Make("a hand on their thigh, one on the chest", [Low(Me, 0, Pal), Chest(Me, 1, Pal)], thigh);
            // (knelt, you're out of reach of theirs: let go of)
            yield return Make("their hand on you", [Hip(Pal, 1, Me)], 17);
            yield return Make("a third one's hand on you", [Hip(Third, 0, Me)], 17);
            yield return Make("a hand let go of halfway", [Hip(Me, 0, Pal), Chest(Me, 1, Pal)], one) with { LetGo = 1.5f };
            yield return Make("both hands, small on tall", [Hip(Me, 0, Pal), Hip(Me, 1, Pal)], small.Item2, small.Item1) with { Sizes = (.86f, 1.14f) };
            // (up on the toes to the hand still as the mouth sends them to their knees: the lean starts over with that)
            yield return Make("both hands, tall on small", [Chest(Me, 0, Pal), Hip(Me, 1, Pal)], tall.Item2, tall.Item1) with { Sizes = (1.14f, .86f), Step = mouth is Mouth.Lick or Mouth.Bob ? 340 : 95 };
            yield return Make("both hands, drawn otherwise", [Hip(Me, 0, Pal), Chest(Me, 1, Pal)], changed) with { Changed = true };
        }
        yield return new("a kiss on the lips, no legs, a hand on their thigh", [Low(Me, 0, Pal)], Mouth.Lips, Legs: false, Apart: .42f, Gap: .3f);
    }

    /// <param name="Palm">How far a palm was from its spot at most (m), the mouth all the way there; <paramref name="PalmAny"/>: with the hand on at all.</param>
    /// <param name="Lips">...the lips, from theirs.</param>
    /// <param name="Early">Frames an arm was posed in before the mouth.</param>
    /// <param name="Step">The furthest anything watched moved from a frame to the next, mm, made up to 60 a second.</param>
    private readonly record struct Saw(float Palm, float PalmAny, float PalmMean, float Lips, int Early, float Step, string Where) {
        public override string ToString() => FormattableString.Invariant($"palm {Palm * 1000:0.0} mm (mean {PalmMean * 1000:0.0}, coming and going {PalmAny * 1000:0.0}), lips {Lips * 1000:0.0} mm, early {Early}, step {Step:0.0} mm ({Where})");
    }

    private static readonly string[] Watch = ["n_hara", "j_sebo_c", "j_kao", "j_ude_a_l", "j_ude_b_l", "j_te_l", "j_ude_a_r", "j_ude_b_r", "j_te_r", "j_asi_b_l", "j_asi_b_r"];

    private static readonly string Rig = Path.Combine(Headless.Meta("Here"), "..", "ArmReach", "rig.txt");

    private static Saw Play(Scene scene, float fps, bool trace = false) {
        var dt = 1 / fps;
        h = Headless.Start();
        Headless.Around(Me, Pal, Third);
        var (mine, theirs) = scene.Sizes == default ? (1f, 1f) : scene.Sizes;
        var people = new Dictionary<nint, Figure> {
            [Me.Address] = new(Me, Here, mine, rig: Rig), [Pal.Address] = new(Pal, Here + new Vector3(0, 0, scene.Apart), theirs, 180, rig: Rig), [Third.Address] = new(Third, Here + new Vector3(-.45f, 0, 0), 1, 90, rig: Rig) };
        h.Setting("Enabled", true);
        foreach(var on in new[] { "KissCrouch", "GrabCrouchOn", "GrabTwist", "SnapToSkin" }) h.Setting(on, true);
        h.Errors.Clear();
        h.Call("armsAhead.PreparePlacedArms|PreparePlacedArms");
        var spots = new List<(object Hold, Figure Who, int Side, Figure On, int Bone, Vector3 Local)>();
        var others = (IDictionary)h.Get("remotes")!;
        var skins = (IDictionary)h.Get("skins.there")!;
        var mouthSpot = scene.Mouth == Mouth.Skin ? new Vector3(.02f, 1.3f, .09f) : default;
        var clouds = new Dictionary<nint, object>();
        object Cloud(nint who) {
            if(clouds.TryGetValue(who, out var had)) return had;
            clouds[who] = skins[who] = had = Headless.New("SkinCloud", ("Done", true));
            return had;
        }
        int Patch(Figure on, nint who, string bone, Vector3 at, Vector3 faces) {
            var cloud = Cloud(who);
            var names = (List<string>)Headless.Field(cloud.GetType(), "BoneNames")!.GetValue(cloud)!;
            var rest = (IDictionary)Headless.Field(cloud.GetType(), "Rest")!.GetValue(cloud)!;
            var points = (IList)Headless.Field(cloud.GetType(), "Vertices")!.GetValue(cloud)!;
            if(!names.Contains(bone)) {
                names.Add(bone);
                var t = on.Pose->ModelPose.Data[Bone(on, bone)];
                rest[bone] = (new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), Vector3.One);
            }
            var (u, v) = (Vector3.Normalize(Vector3.Cross(Vector3.UnitY, faces)), Vector3.Zero);
            v = Vector3.Cross(faces, u);
            var middle = points.Count;
            for(var i = 0; i < 81; i++) {
                var (a, b) = (((i + 40) % 81 % 9 - 4) * .012f, ((i + 40) % 81 / 9 - 4) * .012f);   // (the middle one first)
                points.Add(Headless.New("SkinVertex", ("Rest", at + u * a + v * b), ("RestNormal", faces), ("Bones", new[] { names.IndexOf(bone) }), ("Weights", new[] { 1f }), ("Kind", "Skin"), ("PartBone", bone), ("Index", points.Count), ("OwnSkin", true)));
            }
            return middle;
        }
        foreach(var one in people.Values) one.Stand();
        var skin = Array.FindIndex(((IEnumerable)Headless.Field(Headless.Dll.GetType("GrabbySlappy.ZoneDef", true)!, "All")!.GetValue(null)!).Cast<object>().ToArray(),
            z => (Headless.Field(z.GetType(), "Kind") is { } f ? f.GetValue(z) : z.GetType().GetProperty("Kind")!.GetValue(z))!.ToString() == "Skin");
        var own = (Array)h.Get(Headless.OwnHands)!;
        var sets = new Dictionary<nint, Array> { [Me.Address] = own };
        foreach(var (who, side, on, bone, at, faces) in scene.Holds) {
            var (holder, held) = (people[who.Address], people[on.Address]);
            var size = on == Me ? mine : on == Pal ? theirs : 1;
            var vertex = Patch(held, on.Address, bone, at * size, faces);
            var hold = Headless.New("HandHold", ("Side", side), ("Actor", on.Address), ("Zone", skin), ("HasTarget", true), ("Size", 1f), ("ClickedCloud", Cloud(on.Address)), ("ClickedVertex", vertex), ("NewArm", false));
            if(!sets.TryGetValue(who.Address, out var set)) {
                set = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
                sets[who.Address] = set;
            }
            set.SetValue(hold, side);
            var joint = Bone(held, bone);
            var t = held.Pose->ModelPose.Data[joint];
            spots.Add((hold, holder, side, held, joint, Vector3.Transform(at * size - V(t.Translation), Quaternion.Inverse(Q(t.Rotation)))));
        }
        foreach(var (who, set) in sets) if(who != Me.Address) {
            var remote = Headless.New("RemotePlayer", ("Uid", $"{who}"), ("Owner", who));
            var slots = Headless.Field(remote.GetType(), "Hands")!.GetValue(remote)!;
            for(var side = 0; side < 2; side++) slots.GetType().GetMethod("Take", Headless.Any)!.Invoke(slots, [side, set.GetValue(side)]);
            others[$"{who}"] = remote;
        }
        var kissed = scene.Mouth == Mouth.Skin ? Patch(people[Pal.Address], Pal.Address, "j_sebo_c", mouthSpot * theirs, Vector3.UnitZ) : -2;
        // (its chest's bone: where the mouth goes on them)
        var chest = Bone(people[Pal.Address], "j_sebo_c");
        var kissLocal = Vector3.Zero;
        {
            var t = people[Pal.Address].Pose->ModelPose.Data[chest];
            kissLocal = Vector3.Transform(mouthSpot * theirs - V(t.Translation), Quaternion.Inverse(Q(t.Rotation)));
        }
        var sounds = h.Get("soundPlayer");
        var records = Headless.Field(Headless.Dll.GetType("GrabbySlappy.Skeletons", true)!, "bodies")!;
        var (palm, palmAny, lips, early, step, where) = (0f, 0f, 0f, 0, 0f, "");
        var (sum, count) = (0f, 0);
        var last = new Dictionary<(nint, string), Vector3>();
        var weightAt = new Dictionary<object, float>();
        var from = .5f + (scene.Mouth == Mouth.None ? 99 : 0);
        var until = 3.2f;
        for(var frame = 0; frame < 4.5f * fps; frame++) {
            var time = frame * dt;
            Headless.Dll.GetType("GrabbySlappy.Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            h.Call("BoneUpdate");
            h["lastDt"] = h["lastDtReal"] = dt;
            foreach(var one in people.Values) one.Stand();
            foreach(var (hold, _, _, on, bone, local) in spots) {
                // (as the UI had it: drawn last frame)
                if(time >= scene.LetGo && hold == spots[0].Hold && Headless.HandValue(hold, "Releasing") is false) Headless.Set(hold, "Releasing", true);
                if(frame > 0) continue;
                var t = on.Pose->ModelPose.Data[bone];
                Headless.Set(hold, "SurfaceWorld", on.World(V(t.Translation) + Vector3.Transform(local, Q(t.Rotation))));
                Headless.Set(hold, "OutwardWorld", Vector3.Normalize(on.World(Vector3.UnitZ) - on.World(Vector3.Zero)));
                Headless.Set(hold, "UpWorld", Vector3.UnitY);
            }
            var going = time >= from && time < until;
            if(scene.Mouth is Mouth.Lips or Mouth.Skin) {
                if(going) h.Going("Kisses", "", [new object?[] { Me.Address, Pal.Address, kissed, Vector2.Zero, scene.Legs ? 0 : 16 }]);
                else h.Going("Kisses", "");
            }
            var w = scene.Mouth is Mouth.Lick or Mouth.Bob ? Math.Clamp(MathF.Min((time - from) / .8f, (until + .8f - time) / .8f), 0, 1) : 0;
            if(scene.Mouth is Mouth.Lick or Mouth.Bob) {
                if(w > 0) h.Going("Mouths", "", [new object?[] { Pal.Address, Me.Address, scene.Mouth == Mouth.Lick, null, null }]);
                else h.Going("Mouths", "");
            }
            h["inBoneUpdate"] = true;
            h.Call("stances.BeginStances");
            h.Call("liveHands.ForgetWaiting");
            h.Call("handFrame.ClearPosed");
            var standing = spots.Select(s => HandOnArm(s.Who, s.Side)).ToArray();
            h.Call("liveHands.ApplyHands");
            if(going && w is 0 or 1 && time > from + .1f)
                for(var i = 0; i < spots.Count; i++) if(MathF.Abs(Quaternion.Dot(standing[i], HandOnArm(spots[i].Who, spots[i].Side))) < .9999f) { early++; break; }
            Vector3? aim = null;
            if(scene.Mouth is Mouth.Lick or Mouth.Bob) {
                if(w > 0) {
                    var smooth = w * w * (3 - 2 * w);
                    var at = Here + new Vector3(0, .85f * theirs, scene.Apart - .1f * theirs);
                    var phase = MathF.Sin(time * 5);
                    aim = scene.Mouth == Mouth.Lick ? at + Vector3.UnitY * (.01f * phase) : at + new Vector3(0, 0, -.05f) + new Vector3(0, 0, .03f * phase);
                    var ask = scene.Mouth == Mouth.Lick
                        ? Headless.New("Lean", ("At", at), ("Facing", -Vector3.UnitZ), ("W", smooth), ("Legs", true), ("Lick", true), ("LegsAt", at), ("Paced", true), ("Nod", Vector3.UnitY * (.01f * phase)), ("Sway", phase), ("Fresh", w <= dt / .8f + 1e-4f && time < until), ("Amount", 1f))
                        : Headless.New("Lean", ("At", at - Vector3.UnitZ * .05f), ("Facing", -Vector3.UnitZ), ("W", smooth), ("Legs", true), ("LegsAt", at), ("Paced", true), ("Stroke", new Vector3(0, 0, .03f * phase)), ("Amount", 1f));
                    h.Call("leaning.To", Me.Address, ask);
                    h.Put("oral.oralLegs", Me.Address, new object?[] { h.Get("renderFrame"), smooth });
                }
            } else h.Call("kissing.PoseKisses", sounds);
            if(h.Get("liveHands")!.GetType().GetMethod("ReadyLeft", Headless.Any) != null) {
                h.Call("stances.MouthsDone");
                var readied = new List<nint>();
                h.Call("liveHands.ReadyLeft", readied);
                foreach(var who in readied) h.Call("kissBones.MarkDone", who);
            }
            h.Call("stances.HandsBowsLeft");
            h.Call("stances.KissStancesHold");
            h.Call("liveHands.HandsAfterKiss");
            h.Call("kissBones.KissRecord");
            h["inBoneUpdate"] = false;
            if(scene.Changed) foreach(var one in people.Values) Change(one);
            foreach(var who in people.Keys) h.Call("SkinNow.UpdateDelta|UpdateDelta", who);
            if(frame < 5) h.Call("armsAhead.PreparePlacedArms|PreparePlacedArms");

            // ---- as drawn
            for(var i = 0; i < spots.Count; i++) {
                var (hold, who, side, on, bone, local) = spots[i];
                var t = on.Pose->ModelPose.Data[bone];
                var spot = on.World(V(t.Translation) + Vector3.Transform(local, Q(t.Rotation)));
                Headless.Set(hold, "SurfaceWorld", spot);
                var weight = (float)Headless.HandValue(hold, "Weight")!;
                var been = weightAt.GetValueOrDefault(hold);
                weightAt[hold] = weight;
                if(weight < 1 || been < 1 || Headless.HandValue(hold, "Releasing") is true || time < .45f || frame < 10) continue;
                var off = Vector3.Distance(PalmOf(who, side), spot);
                if(off > palmAny) palmAny = off;
                (sum, count) = (sum + off, count + 1);
                if(time > from + 1.4f && time < until && off > palm || scene.Mouth == Mouth.None && time > 2 && off > palm) palm = off;
            }
            if(going && time > from + 1.6f) {
                var lip = people[Me.Address].Lip();
                var to = scene.Mouth switch { Mouth.Lips => people[Pal.Address].Lip(), Mouth.Skin => On(people[Pal.Address], chest, kissLocal), _ => aim ?? lip };
                if(!scene.Changed) lips = MathF.Max(lips, Vector3.Distance(lip, to));
            }
            if(trace) {
                var mineNow = people[Me.Address];
                string P(Vector3 v) => FormattableString.Invariant($"{(v.X - Here.X) * 1000,5:0} {(v.Y - Here.Y) * 1000,5:0} {(v.Z - Here.Z) * 1000,5:0}");
                Console.WriteLine($"{time:0.000} | hips {P(mineNow.At("n_hara"))} | chest {P(mineNow.At("j_sebo_c"))} | head {P(mineNow.At("j_kao"))} | lip {P(mineNow.Lip())}" +
                    string.Concat(spots.Select(s => FormattableString.Invariant($" | {s.Side}: {(Vector3.Distance(PalmOf(s.Who, s.Side), s.On.World(V(s.On.Pose->ModelPose.Data[s.Bone].Translation) + Vector3.Transform(s.Local, Q(s.On.Pose->ModelPose.Data[s.Bone].Rotation)))) * 1000),5:0} {P(s.Who.At(s.Side == 0 ? "j_te_l" : "j_te_r"))} to {P((Vector3)Headless.HandValue(s.Hold, "TargetWorld")!)}"))));
            }
            foreach(var (who, one) in people)
                foreach(var name in Watch) {
                    var now = one.At(name);
                    if(last.TryGetValue((who, name), out var was) && Vector3.Distance(was, now) * 1000 * fps / 60 is var moved && !(moved <= step)) (step, where) = (moved, $"{(who == Me.Address ? "" : who == Pal.Address ? "their " : "the third's ")}{name} at {time:0.00} s");
                    last[(who, name)] = now;
                }
        }
        if(trace) {
            foreach(var (hold, who, side, _, _, _) in spots) Console.WriteLine($"   {side}: away {Headless.HandValue(hold, "Away")} {Headless.HandValue(hold, "AwayWhy")}, weight {Headless.HandValue(hold, "Weight")}, landed {Headless.HandValue(hold, "LandedHow")}, wrist {who.At(side == 0 ? "j_te_l" : "j_te_r") - Here}, wanted {(Vector3)Headless.HandValue(hold, "TargetWorld")! - Here}, spot {(Vector3)Headless.HandValue(hold, "SurfaceWorld")! - Here}");
            foreach(var e in h.Errors.Take(3)) Console.WriteLine("   " + e);
        }
        return new(palm, palmAny, count > 0 ? sum / count : 0, lips, early, step, where);
    }

    private static Vector3 V(FFXIVClientStructs.Havok.Common.Base.Math.Vector.hkVector4f v) => new(v.X, v.Y, v.Z);
    private static Quaternion Q(FFXIVClientStructs.Havok.Common.Base.Math.Quaternion.hkQuaternionf q) => new(q.X, q.Y, q.Z, q.W);

    private static Vector3 On(Figure one, int bone, Vector3 local) {
        var t = one.Pose->ModelPose.Data[bone];
        return one.World(V(t.Translation) + Vector3.Transform(local, Q(t.Rotation)));
    }

    // (the body may go to a hold before the mouth, the arm as it hangs with it)
    private static Quaternion HandOnArm(Figure of, int side) => Quaternion.Inverse(of.TurnOf(side == 0 ? "j_ude_a_l" : "j_ude_a_r")) * of.TurnOf(side == 0 ? "j_te_l" : "j_te_r");

    private static int Bone(Figure of, string name) {
        for(var i = 0; i < of.Pose->ModelPose.Length; i++) if(of.Pose->Skeleton->Bones[i].Name.String == name) return i;
        throw new KeyNotFoundException(name);
    }

    /// <summary>Between the wrist and the knuckles: as source has a palm's middle, near enough to tell two builds apart.</summary>
    private static Vector3 PalmOf(Figure one, int side) {
        var s = side == 0 ? "l" : "r";
        return Vector3.Lerp(one.At("j_te_" + s), (one.At("j_hito_a_" + s) + one.At("j_naka_a_" + s) + one.At("j_ko_a_" + s)) / 3, .6f);
    }

    // A longer back and longer legs than the game has them: every bone moved off its parent, its children with it.
    private static void Change(Figure one) {
        var pose = one.Pose;
        var count = pose->ModelPose.Length;
        Span<Vector3> by = stackalloc Vector3[count];
        for(var i = 1; i < count; i++) {
            var up = pose->Skeleton->ParentIndices[i];
            by[i] = up < 0 ? default : by[up];
            var name = pose->Skeleton->Bones[i].Name.String;
            if(name == "n_hara") by[i] += new Vector3(0, .02f, 0);
            if(name is "j_sebo_b" or "j_sebo_c" && up >= 0) by[i] += (V(pose->ModelPose.Data[i].Translation) - V(pose->ModelPose.Data[up].Translation)) * .12f;
        }
        for(var i = 1; i < count; i++) {
            ref var t = ref pose->ModelPose.Data[i].Translation;
            (t.X, t.Y, t.Z) = (t.X + by[i].X, t.Y + by[i].Y, t.Z + by[i].Z);
        }
    }
}
