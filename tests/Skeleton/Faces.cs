using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy.Tests;

// The faces worn (source/Faces.cs), on a face made up here with every bone there's a pose for. What goes on is put where the plugin has it,
// the frame's own steps are run, and what the bones are then is held against faces.txt: written down before the faces were a class of their
// own. "dotnet run -- write" writes it anew, only when it's meant to change.
internal static unsafe partial class Program {
    private static string FaceNumbers([CallerFilePath] string path = "") => Path.Combine(Path.GetDirectoryName(path)!, "faces.txt");

    /// <summary>What's asked of the faces, whatever has it.</summary>
    private static class Worn {
        internal static void Chance(int seed) {
            var (of, name) = (h.Get("faces")!, "random");
            Headless.Field(of.GetType(), name)!.SetValue(of, new Random(seed));
        }
        internal static void Hit(nint who, float speed) => Call("faces.Impact", who, speed);
        internal static void Drive(nint who, float arousal, int show) => Call("faces.Drive", who, arousal, show);
        internal static float Rolled(nint who) => (float)Call("faces.EyesRolledBack", who)!;
        internal static void Demo(int which) {
            var demo = h.Get("faces")!.GetType().GetProperty("Demo", Headless.Any)!.GetValue(h.Get("faces"))!;
            demo.GetType().GetMethod("Select", Headless.Any)!.Invoke(demo, [which]);
        }
        internal static IDictionary Moods => (IDictionary)h.Get("faces.moods")!;
        internal static void Heard(object remote, JsonElement state) { Call("ReceiveFaceMood", remote, state); Call("ReceiveIdleFace", remote, state); }
    }

    /// <summary>A step of the bone update, or of what's done once it's drawn, by its name there.</summary>
    private static void Step(string list, string name) {
        var lists = h.Get("frames.frameLists")!;
        var steps = (Array)Headless.Field(lists.GetType().GetProperty(list, Headless.Any)!.PropertyType, "steps")!.GetValue(lists.GetType().GetProperty(list, Headless.Any)!.GetValue(lists))!;
        foreach(var step in steps) if((string)Headless.Field(step.GetType(), "Name")!.GetValue(step)! == name) { ((Action)Headless.Field(step.GetType(), "Run")!.GetValue(step)!)(); return; }
        throw new MissingMemberException(list, name);
    }

    private static Bone[]? faceMade;
    /// <summary>Every bone the poses have, each against the one it hangs on, the tongue and the lower lip on the jaw.</summary>
    private static Bone[] WholeFace() {
        if(faceMade != null) return faceMade;
        var names = Of("FacePoses").GetFields(Headless.Any).Where(f => f.Name.StartsWith("Face") && f.FieldType.IsArray).SelectMany(f => ((IEnumerable)f.GetValue(null)!).Cast<object>())
            .Select(d => (string)d.GetType().GetProperty("Bone", Headless.Any)!.GetValue(d)!).Append("j_ago").Append("j_f_ago").Append("j_f_eye_l").Append("j_f_eye_r").Distinct().Order(StringComparer.Ordinal).ToList();
        string On(string name) => name switch {
            "j_f_bero_02" => "j_f_bero_01", "j_f_bero_03" => "j_f_bero_02", "j_f_bero_01" => "j_f_ago",
            _ when name.Contains("lip_02") => name.Replace("lip_02", "lip_01"),
            _ when name.Contains("dlip") || name.Contains("dmlip") => "j_f_ago",
            _ => "j_kao" };
        var bones = new List<Bone> { new("j_kao", -1, new(0, 1.5f, .02f), Turned(1)) };
        while(names.Count > 0) {
            foreach(var name in names.ToArray()) {
                var on = bones.FindIndex(b => b.Name == On(name));
                if(on < 0 && names.Contains(On(name))) continue;
                var i = bones.Count;
                var side = name.EndsWith("_l") ? -1 : name.EndsWith("_r") ? 1 : 0;
                var at = name.StartsWith("j_f_bero") ? new Vector3(name.EndsWith("01") ? .03f : .016f, -.004f, 0) : new Vector3(.05f + .001f * (i % 9), -.03f + .002f * (i % 23), side * (.012f + .001f * (i % 11)));
                bones.Add(new(name, Math.Max(on, 0), at, Turned(i)));
                names.Remove(name);
            }
        }
        return faceMade = bones.ToArray();
        static Quaternion Turned(int i) => Quaternion.CreateFromAxisAngle(Vector3.Normalize(new(1 + i % 3, i % 5, 1)), i * 3 % 40 * MathF.PI / 180);
    }

    /// <summary>Somebody with such a face: you, or somebody beside you.</summary>
    private sealed class Faced {
        internal readonly nint Who;
        internal readonly Place Head;
        internal readonly hkQsTransformf[] Game;
        internal float Rolled;
        private readonly Dalamud.Game.ClientState.Objects.Types.IGameObject[] around;

        internal Faced(bool you) {
            // (some faces sway by the address of who wears them: always the same one by that)
            Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter one;
            do one = Headless.Someone("Testc Probe", you ? 0 : 1, default); while((one.Address >> 4) % 97 != 7);
            around = you ? [one] : [Me, one];
            Head = new Place(128).Make(WholeFace());
            Game = Bones(Head);
            for(var i = 1; i < Game.Length; i++) {
                var (on, b) = (Game[Head.Skeleton->ParentIndices[i]], WholeFace()[i]);
                var turn = new Quaternion(on.Rotation.X, on.Rotation.Y, on.Rotation.Z, on.Rotation.W);
                // (the game has it doing something: not quite at rest)
                Game[i] = At(new Vector3(on.Translation.X, on.Translation.Y, on.Translation.Z) + Vector3.Transform(b.At + new Vector3(.0004f, 0, .0002f * (i % 3)), turn), Quaternion.Normalize(turn * b.Turn * Quaternion.CreateFromYawPitchRoll(.02f, 0, .01f * (i % 4))));
            }
            Who = Dressed(one.Address, new Place(32).Make(new Bone("j_kosi", -1, new(0, 1, 0), Round(20)), new Bone("j_kubi", 0, new(0, 1.4f, 0), Round(80)), new Bone("j_kao", 1, new(0, 1.5f, .02f), Round(80))), Head, 2);
            var stood = (GameSkeleton*)((CharacterBase*)((GameObject*)Who)->DrawObject)->Skeleton;
            (stood->Transform.Rotation, stood->Transform.Scale) = (Quaternion.Identity, Vector3.One);
            Headless.Around(around);
            Phase();
        }

        internal void Frame(Action<int>? each, int frame) {
            Headless.Around(around);
            Call("BoneUpdate");
            Phase();
            Game.CopyTo(new Span<hkQsTransformf>(Head.Pose->ModelPose.Data, Game.Length));
            each?.Invoke(frame);
            Step("Bones", "faces");
            Rolled = Worn.Rolled(Who);
            Step("Drawn", "faces as drawn");
        }

        /// <summary>Its bones, each against the one it hangs on, those that aren't as the game had them.</summary>
        internal IEnumerable<string> Told(string when) {
            var now = Bones(Head);
            for(var i = 0; i < now.Length; i++) {
                if(MemoryMarshal.AsBytes<hkQsTransformf>(now.AsSpan(i, 1)).SequenceEqual(MemoryMarshal.AsBytes<hkQsTransformf>(Game.AsSpan(i, 1)))) continue;
                var t = now[i];
                yield return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{when}; {WholeFace()[i].Name}: {t.Translation.X:0.000000} {t.Translation.Y:0.000000} {t.Translation.Z:0.000000} {t.Rotation.X:0.00000} {t.Rotation.Y:0.00000} {t.Rotation.Z:0.00000} {t.Rotation.W:0.00000} {t.Scale.X:0.00000} {t.Scale.Y:0.00000} {t.Scale.Z:0.00000}");
            }
        }
    }

    private static Stopwatch time = null!;
    private static double Now => time.Elapsed.TotalSeconds;
    private static void At(double seconds) => typeof(Stopwatch).GetField("_elapsed", Headless.Any)!.SetValue(time, (long)(seconds * Stopwatch.Frequency));
    private const float Took = 1 / 60f;

    private static readonly (string Name, object Value)[] FaceSettings = [
        ("FacesOn", true), ("FaceStrength", 1f), ("FaceStyle", 0), ("FaceGiverStyle", 0), ("FaceTongue", false), ("FaceGiverTongue", false), ("FaceTongueLift", 0f), ("FaceTongueSide", 0f), ("FaceDrool", false),
        ("IdleFace", 0), ("IdleFaceMouth", 0), ("IdleFaceCombine", false), ("IdleFaceLinked", true), ("IdleFaceStrength", .8f), ("IdleMouthStrength", .8f), ("IdleCheekStrength", .8f), ("IdleFaceTongue", false), ("IdleFaceTongueLift", 0f), ("IdleFaceTongueSide", 0f), ("IdleFaceInEmotes", true)];

    private static readonly string[] MoodSaid = ["Arousal", "ArousalShown", "Show", "Strength", "KissHide", "GameFace", "PropOver", "Kick", "Giver", "Mouth", "In", "Idle", "TongueWanted", "DroolWanted", "FacePosed"];

    /// <summary>Somebody's face after so many frames of something.</summary>
    /// <param name="set">Settings that aren't as they come.</param>
    private static List<string> Wears(string what, Faced one, int frames, Action<int>? each, params (string Name, object Value)[] set) {
        foreach(var (name, value) in FaceSettings) h[name] = value;
        foreach(var (name, value) in set) h[name] = value;
        for(var f = 0; f < frames; f++) {
            At(Now + Took);
            one.Frame(each, f);
        }
        var told = one.Told(what).ToList();
        told.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{what}: {told.Count} bones, the eyes rolled back {one.Rolled:0.000}"));
        if(Worn.Moods[one.Who] is { } mood) told.Add($"{what}: {string.Join(' ', MoodSaid.Select(name => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name} {Convert.ToSingle(Headless.Field(mood.GetType(), name)!.GetValue(mood)):0.00000}")))}");
        return told;
    }

    private static void Takes(Faced? on, int which = 0, Faced? from = null) =>
        h.Going("Dps", "dpsNow", on == null && from == null ? [] : [new object?[] { from?.Who ?? 0x40, on?.Who ?? 0x40, which, null }]);

    private static object Pal(Faced one, string says) {
        var remote = Headless.New("RemotePlayer", ("Owner", one.Who));
        h.Put("remotes", "invented", remote);
        using var said = JsonDocument.Parse(says);
        Worn.Heard(remote, said.RootElement);
        return remote;
    }

    /// <summary>Both hands at the corners of the mouth.</summary>
    private static void Signs(Faced one) {
        var kind = Enum.Parse(Headless.Kind("Gesture")!, "CheekHook");
        object Arm(int side) {
            var arm = Activator.CreateInstance(Headless.Kind("SignArm")!, Headless.Any, null, [side, Headless.New("SignChoice", ("Kind", kind), ("Sides", 3), ("Animate", true))], null)!;
            foreach(var (name, value) in new (string, object)[] { ("Posed", true), ("FaceWeight", .8f), ("TongueWeight", 1f), ("Time", 2f), ("Travel", .6f + .2f * side) }) Headless.Set(arm, name, value);
            return arm;
        }
        h.Put("signArms", new object[] { one.Who, 0 }, Arm(0), new object[] { one.Who, 1 }, Arm(1));
    }

    /// <summary>Something held at their lips, shown so much.</summary>
    private static void Held(Faced one, float show) {
        var make = Headless.Dll.GetType("SlappyProps.FaceCue")!.GetConstructors().MaxBy(c => c.GetParameters().Length)!;
        var said = new Dictionary<string, object> { ["Actor"] = (long)one.Who, ["Show"] = show, ["Mouth"] = .4f, ["Pucker"] = .6f, ["Inhale"] = .7f, ["Lids"] = .3f, ["Smile"] = .2f, ["Swallow"] = .5f, ["Round"] = .006f };
        var scene = RuntimeHelpers.GetUninitializedObject(Headless.Dll.GetType("SlappyProps.PropScene")!);
        var faces = Headless.Field(scene.GetType(), "faces")!;
        var list = (IList)Activator.CreateInstance(faces.FieldType)!;
        list.Add(make.Invoke(make.GetParameters().Select(p => said.TryGetValue(p.Name!, out var value) ? value : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray()));
        faces.SetValue(scene, list);
        h["props.scene"] = scene;
        h.Put("props.items", 1, null);
    }

    /// <summary>All that's in faces.txt, worked out now.</summary>
    private static List<string> FacesNow() {
        var lines = new List<string>();
        void Go(string what, Faced one, int frames, Action<int>? each, params (string, object)[] set) => lines.AddRange(Wears(what, one, frames, each, set));
        Faced Begin(bool you) { Takes(null); h.Going("Kisses", ""); h.Put("remotes"); h.Put("signArms"); h.Put("tipsiness.people"); h.Put("standing.swaying"); h.Put("props.items"); h["props.scene"] = null; (h["climaxAt"], h["receiverClimaxAt"]) = (-100.0, -100.0); At(Math.Floor(Now) + 200); Worn.Chance(5); return new Faced(you); }

        // ---- in a DPS
        var one = Begin(true);
        Takes(one);
        Go("taking it", one, 40, null);
        Go("taking it, harder", one, 120, f => { if(f % 24 == 0) Worn.Hit(one.Who, 1f + f * .02f); });
        Go("kissing meanwhile", one, 8, _ => h.Going("Kisses", "", [new object?[] { one.Who, (nint)0x40, -2, Vector2.Zero, 0 }]));
        h.Going("Kisses", "");
        Takes(null);
        Go("over", one, 60, null);
        one = Begin(true);
        Takes(null, from: one);
        Go("giving it", one, 100, f => { if(f % 20 == 0) Worn.Hit(one.Who, 2.4f); }, ("FaceStrength", 1.4f));
        Go("in the mouth, giving", one, 20, f => { if(f == 0) Worn.Drive(one.Who, .9f, 3); });
        one = Begin(true);
        Takes(one, 2);
        Go("in the mouth: left alone", one, 30, null);
        one = Begin(false);
        Takes(one);
        Go("a style, the tongue out", one, 90, f => { if(f % 30 == 0) Worn.Hit(one.Who, 2f); }, ("FaceStyle", 18), ("FaceTongue", true), ("FaceTongueLift", 12f), ("FaceTongueSide", -8f));
        one = Begin(false);
        Takes(one);
        Go("another style", one, 90, f => { if(f % 30 == 0) Worn.Hit(one.Who, 2f); }, ("FaceStyle", 14), ("FaceTongue", true));
        foreach(var (show, name) in new[] { (1, "coming"), (2, "the glow after"), (3, "about to") }) {
            one = Begin(false);
            Takes(one);
            Go($"the timeline: {name}", one, 50, f => { if(f == 20) Worn.Drive(one.Who, .8f, show); });
        }

        // ---- a climax, on its own
        one = Begin(true);
        Go("a receiver's climax", one, 100, f => { if(f == 0) h["receiverClimaxAt"] = Now; });
        one = Begin(true);
        Go("a giver's climax", one, 80, f => { if(f == 0) h["climaxAt"] = Now; });

        // ---- idle
        one = Begin(true);
        Go("idle", one, 60, null, ("IdleFace", 201));
        Go("idle, changed for another, with the tongue", one, 60, null, ("IdleFace", 220), ("IdleFaceTongue", true), ("IdleFaceTongueLift", 10f));
        Go("idle, combined, each part its own strength", one, 60, null, ("IdleFace", 203), ("IdleFaceCombine", true), ("IdleFaceMouth", 210), ("IdleFaceLinked", false), ("IdleFaceStrength", 1.6f), ("IdleMouthStrength", .4f), ("IdleCheekStrength", 2f));
        Go("idle, let go of", one, 2, null);
        foreach(var id in new[] { 4, 101, 205, 217, 219 }) {
            one = Begin(true);
            Go($"idle {id}", one, 150, null, ("IdleFace", id), ("IdleFaceStrength", 1.2f));
        }
        one = Begin(true);
        Go("idle, giving way to an animation's own", one, 60, null, ("IdleFace", 201), ("IdleFaceInEmotes", false));
        one = Begin(true);
        Go("idle first", one, 60, null, ("IdleFace", 201));
        Takes(one);
        Go("...then a DPS", one, 60, null, ("IdleFace", 201), ("IdleFaceInEmotes", false));

        // ---- a sign's, one drunk, a prop's: on its own, and over a DPS's
        one = Begin(true);
        Signs(one);
        Go("a sign's", one, 60, null, ("IdleFace", 201));
        one = Begin(true);
        h.Put("tipsiness.people", one.Who, Headless.New("Tipsiness+Level", ("Wired", .4f)));
        h.Put("standing.swaying", one.Who, Headless.New("StandingBody+Swaying", ("Lids", .6f), ("Weight", 1f)));
        Go("drunk", one, 60, null);
        one = Begin(true);
        Held(one, .5f);
        Go("something at the lips", one, 60, null);
        one = Begin(true);
        Takes(one);
        Go("...nothing yet, in a DPS", one, 60, null);
        Held(one, .9f);
        Go("...at them in a DPS", one, 40, f => { if(f == 0) Worn.Hit(one.Who, 2f); });

        // ---- a pair's
        one = Begin(false);
        Pal(one, "{\"idf\":[210,1.1,1,0,-9,0.5,0.7,203],\"idfe\":0,\"idts\":6}");
        Go("a pair's idle face", one, 60, null);
        Takes(one);
        Pal(one, "{\"fm\":[1,1.2],\"fms\":16,\"fmtg\":1,\"fmtl\":7}");
        Go("a pair's in a DPS", one, 90, f => { if(f % 25 == 0) Worn.Hit(one.Who, 1.5f); });

        // ---- the dev's demo
        one = Begin(true);
        Worn.Demo(3);
        Go("the demo", one, 150, null);

        // ---- one chosen, in a DPS
        void Hits(int f) { if(f % 20 == 0) { Worn.Hit(one.Who, 2f); Worn.Drive(one.Who, .9f, 1); } }
        one = Begin(true);
        Takes(one);
        Go("a DPS's", one, 90, Hits, ("IdleFace", 201), ("IdleFaceInEmotes", false));
        Go("...its own chosen for emotes too, while it's on", one, 120, Hits, ("IdleFace", 201));
        Takes(one, 2);
        Go("...in the mouth", one, 20, Hits, ("IdleFace", 201));
        Takes(null);
        Go("...and over", one, 30, null, ("IdleFace", 201));
        one = Begin(true);
        Takes(null, from: one);
        Go("no reactive faces", one, 60, Hits, ("IdleFace", 201), ("IdleFaceInEmotes", false), ("FacesOn", false));
        one = Begin(false);
        Pal(one, "{\"idf\":[201,0.8,0,0,0],\"fm\":[0,1]}");
        Takes(one);
        Go("a pair's, no word of the switch", one, 60, Hits);
        Pal(one, "{\"idf\":[201,0.8,0,0,0],\"idfe\":0,\"fm\":[0,1]}");
        Go("a pair's, it's off and no reactive faces", one, 120, Hits);
        return lines;
    }

    /// <summary>Whether the face somebody chose is what they wear: every case there is.</summary>
    private static void WhichFace() {
        var worn = Of("IdleFaces").GetMethod("ChosenWorn", Headless.Any)!;
        var off = new List<string>();
        foreach(var dps in new[] { false, true }) foreach(var reactive in new[] { false, true }) foreach(var chosen in new[] { false, true }) foreach(var emotes in new[] { false, true }) foreach(var mouth in new[] { false, true }) {
            var should = (dps, reactive, chosen, emotes, mouth) switch {
                (_, _, false, _, _) => false,          // nothing chosen
                (false, _, true, _, _) => true,        // no DPS
                (true, _, true, _, true) => false,     // the mouth has its own
                (true, _, true, true, false) => true,  // Play in emotes
                (true, true, true, false, false) => false,
                (true, false, true, false, false) => true };
            if((bool)worn.Invoke(null, [dps, reactive, chosen, emotes, mouth])! != should) off.Add($"in a DPS {dps}, reactive faces {reactive}, chosen {chosen}, play in emotes {emotes}, in the mouth {mouth}");
        }
        Check("a face that was chosen: worn when it should be, all 32 cases", off.Count == 0, string.Join("\n     ", off));
    }

    private static void FacesWorn(bool write) {
        WhichFace();
        Headless.Around(Me);
        h = Headless.Start();
        time = (Stopwatch)h.Get("clock")!;
        time.Stop();
        h["lastDt"] = Took;

        FacesNow();   // (the first time around: only so that all of it is compiled)
        At(5000);   // (what moves on its own goes by the time)
        var now = FacesNow();
        if(write) { File.WriteAllLines(FaceNumbers(), now); Console.WriteLine($"{now.Count} lines written"); }
        var kept = File.ReadAllLines(FaceNumbers());
        var off = now.Zip(kept, Off).OfType<string>().ToList();
        Check($"faces as before: {kept.Length} bones and eyes", now.Count == kept.Length && off.Count == 0, $"{now.Count} lines, {off.Count} off: {string.Join("\n     ", off.Take(8))}");
        Check("...and every number of them is one", !now.Any(l => l.Contains("NaN") || l.Contains("∞")));
        time.Start();
    }
}
