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
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy.Tests;

// Mouths and holes opened by what's in them (source/MouthFace.cs, HoleOpen.cs), on a face and a body made up here. mouths.txt has what the bones
// were before the two were classes of their own (upstream's numbers, but for what the notes in source say): "dotnet run -- write" writes it anew,
// only when it's meant to change.
internal static unsafe partial class Program {
    private static string MouthNumbers([CallerFilePath] string path = "") => Path.Combine(Path.GetDirectoryName(path)!, "mouths.txt");

    /// <summary>What's asked of the two, whatever has it.</summary>
    private static class Asks {
        internal static void In(nint on, float inside, float girth = 1f) => Call("openMouths.Note", on, inside, 1f, girth);
        internal static void Lick(nint on, float phase) => Call("openMouths.Lick", on, 1f, true, phase);
        internal static void Mouths() => Call("openMouths.Apply");
        internal static void Drawn() { Call("faces.Record"); Of("PosedBones").GetMethod("Drawn", Headless.Any)!.Invoke(null, null); }
        internal static Vector3? Middle(nint on) { object?[] args = [on, null]; return (bool)h.Get("openMouths")!.GetType().GetMethod("Middle", Headless.Any)!.Invoke(h.Get("openMouths"), args)! ? (Vector3)args[1]! : null; }
        internal static float Room(nint on) => (float)Call("openMouths.RoomNow", on)!;
        internal static void Hole(nint on, int which, float inside, float girth = 1f) => Call("openHoles.Note", on, which, inside, 1f, girth);
        internal static void Clit(nint on, Vector3 by) => Call("openHoles.LickClit", on, by);
        internal static void Holes() { Call("openHoles.Apply"); Call("openHoles.ApplyClits"); }
        internal static object? HoleOf(nint on, int which) => ((IDictionary)h.Get("openHoles.states")!)[(on, which)];
        internal static void Came(nint from) => Call("openHoles.CameIn", from);
    }

    /// <summary>A face the shape was made on, but bigger, turned, put elsewhere, or with its left and right swapped.</summary>
    private static Bone[] Face(float size, float degrees, bool mirrored) {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new(1, 2, 3)), degrees * MathF.PI / 180);
        Vector3 Here(Vector3 at) => new Vector3(0, 1.5f, .02f) + Vector3.Transform((mirrored ? at with { X = -at.X } : at) * size, turn);
        Quaternion Turned(int i) => Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(Vector3.Normalize(new(1 + i % 3, i % 5, 1)), i * 7 * MathF.PI / 180));
        var bones = new List<Bone> { new("j_kao", -1, Here(new(0, -.03f, -.05f)), turn) };
        foreach(ITuple mark in (IEnumerable)h.Get("openMouths.MouthMarks")!) bones.Add(new((string)mark[0]!, 0, Here((Vector3)mark[1]!), turn));
        // (lips in a ring, the rest behind them)
        foreach(ITuple shape in (IEnumerable)h.Get("openMouths.MouthShape")!) {
            var (name, i) = ((string)shape[0]!, bones.Count);
            var round = i * .7f;
            var at = name.Contains("lip") ? new Vector3(.022f * MathF.Cos(round), -.014f + .006f * MathF.Sin(round), .07f - .004f * MathF.Abs(MathF.Cos(round))) : new Vector3(name.EndsWith("_l") ? .02f : name.EndsWith("_r") ? -.02f : 0, -.02f, .03f + .001f * (i % 7));
            bones.Add(new(name, 0, Here(at), Turned(i)));
        }
        bones.Add(new("j_f_hoho_l", 0, Here(new(.035f, -.01f, .045f)), Turned(3)));
        bones.Add(new("j_f_hoho_r", 0, Here(new(-.035f, -.01f, .045f)), Turned(4)));
        // (what hangs on a lip, and on that)
        var lip = bones.FindIndex(b => b.Name == "j_f_dlip_01_l");
        bones.Add(new("ring", lip, bones[lip].At + new Vector3(.001f, -.002f, .003f), Turned(5)));
        bones.Add(new("ring_end", bones.Count - 1, bones[lip].At + new Vector3(.001f, -.006f, .003f), Turned(6)));
        return bones.ToArray();
    }

    private static Bone[] Hips() {
        var bones = new List<Bone> { new("j_kosi", -1, new(0, 1, 0), Round(20)), new("j_kubi", -1, new(0, 1.4f, 0), Round(80)), new("j_kao", 1, new(0, 1.5f, .02f), Round(80)) };
        foreach(ITuple mark in (IEnumerable)h.Get("openHoles.HoleMarks")!) bones.Add(new((string)mark[0]!, 0, (Vector3)mark[1]! * 1.1f, Round(bones.Count * 5)));
        foreach(var name in new[] { "iv_inshin_l", "iv_koumon_r", "iv_kuritto" }) { var on = bones.FindIndex(b => b.Name == name); bones.Add(new(name + "_end", on, bones[on].At + new Vector3(.004f, .002f, 0), Round(33))); }
        return bones.ToArray();
    }

    /// <summary>Somebody with both, stood where the camera is, and their bones as the game had them.</summary>
    private sealed class Someone {
        internal readonly nint Who;
        internal readonly Place Body, Head;
        private readonly hkQsTransformf[] body, head;
        private readonly Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter one;

        internal Someone(float size = 1, float degrees = 0, bool mirrored = false) {
            Body = new Place(32).Make(Hips());
            Head = new Place(64).Make(Face(size, degrees, mirrored));
            Who = Drawn(Body, Head, 2, out one);
            var stood = (GameSkeleton*)((CharacterBase*)((GameObject*)Who)->DrawObject)->Skeleton;
            stood->Transform.Rotation = Quaternion.Identity;
            stood->Transform.Scale = Vector3.One * size;
            (body, head) = (Bones(Body), Bones(Head));
            Phase();
        }
        internal void Posed() { body.CopyTo(new Span<hkQsTransformf>(Body.Pose->ModelPose.Data, body.Length)); head.CopyTo(new Span<hkQsTransformf>(Head.Pose->ModelPose.Data, head.Length)); }

        /// <summary>A frame: posed by the game or not, something done, drawn.</summary>
        internal void Frame(Action what, bool posed = true) {
            Headless.Around(Me, one);
            Call("BoneUpdate");
            Phase();
            if(posed) Posed();
            what();
        }

        /// <summary>Its bones that aren't as the game had them, as text.</summary>
        internal IEnumerable<string> Told(string when) {
            foreach(var (p, was) in new[] { (Body, body), (Head, head) }) {
                var now = Bones(p);
                for(var i = 0; i < now.Length; i++) {
                    if(MemoryMarshal.AsBytes<hkQsTransformf>(now.AsSpan(i, 1)).SequenceEqual(MemoryMarshal.AsBytes<hkQsTransformf>(was.AsSpan(i, 1)))) continue;
                    var t = now[i];
                    yield return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{when}; {i} {(p == Body ? "body" : "face")}: {t.Translation.X:0.000000} {t.Translation.Y:0.000000} {t.Translation.Z:0.000000} {t.Rotation.X:0.00000} {t.Rotation.Y:0.00000} {t.Rotation.Z:0.00000} {t.Rotation.W:0.00000} {t.Scale.X:0.00000} {t.Scale.Y:0.00000} {t.Scale.Z:0.00000}");
                }
            }
        }
    }

    private static string Spot(Vector3? at) => at is { } p ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{p.X:0.000000} {p.Y:0.000000} {p.Z:0.000000}") : "none";

    /// <summary>All that's in mouths.txt, worked out now.</summary>
    private static List<string> MouthsNow() {
        var lines = new List<string>();
        void Mouth(string what, Someone one, int frames, Action<int> each, bool posed = true, Action? after = null) {
            for(var f = 0; f < frames; f++) {
                one.Frame(() => { each(f); Asks.Mouths(); }, posed || f == 0);
                if(f == frames - 1) lines.AddRange(one.Told(what));
                after?.Invoke();
                Asks.Drawn();
            }
        }
        // (the first time around: only so that all of it is compiled)
        var first = new Someone();
        Mouth("", first, 2, _ => Asks.In(first.Who, .02f));
        lines.Clear();

        foreach(var (name, one) in new[] { ("as made", new Someone()), ("bigger and turned", new Someone(1.3f, 40)), ("mirrored", new Someone(.8f, -65, true)) }) {
            Mouth($"{name}, 2 cm in", one, 3, _ => Asks.In(one.Who, .02f));
            lines.Add($"{name}, the middle: {Spot(Asks.Middle(one.Who))}");
            lines.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name}, room: {Asks.Room(one.Who):0.000000}"));
        }
        var thick = new Someone(1.1f, 10);
        Mouth("thick, down the throat", thick, 25, _ => Asks.In(thick.Who, .2f, 1.9f));
        thick.Posed();
        lines.Add($"thick, the middle: {Spot(Asks.Middle(thick.Who))}");
        Mouth("...pulling out", thick, 6, f => Asks.In(thick.Who, .2f - .012f * f, 1.9f));
        var licks = new Someone();
        Mouth("licking", licks, 12, f => Asks.Lick(licks.Who, f * .5f));
        var paused = new Someone();
        Mouth("paused, not posed again", paused, 8, _ => Asks.In(paused.Who, .04f), posed: false);
        Mouth("...and changed after us", paused, 4, _ => Asks.In(paused.Who, .04f), posed: false, after: () => { for(var i = 0; i < 40; i++) paused.Head.Pose->ModelPose.Data[i].Translation.Y += .001f; });

        void Hole(string what, Someone one, int frames, Action each, bool posed = true) {
            for(var f = 0; f < frames; f++) {
                one.Frame(() => { each(); Asks.Holes(); }, posed || f == 0);
                if(f == frames - 1) lines.AddRange(one.Told(what));
                Asks.Drawn();
            }
        }
        foreach(var (which, name) in new[] { (0, "pussy"), (1, "butthole") }) {
            var (usual, wide) = (new Someone(), new Someone());
            Hole($"{name}", usual, 6, () => Asks.Hole(usual.Who, which, .05f));
            Hole($"{name}, thick, not posed again", wide, 12, () => Asks.Hole(wide.Who, which, .05f, 2f), posed: false);
        }
        var licked = new Someone();
        Hole("clit", licked, 2, () => Asks.Clit(licked.Who, new(.002f, .004f, -.001f)));
        Hole("clit, open", licked, 5, () => { Asks.Clit(licked.Who, new(.002f, .004f, -.001f)); Asks.Hole(licked.Who, 0, .05f); });
        return lines;
    }

    private static string? Off(string now, string kept) {
        if(now == kept) return null;
        var (a, b) = (now.Split(' '), kept.Split(' '));
        if(a.Length != b.Length) return now;
        for(var i = 0; i < a.Length; i++)
            if(a[i] != b[i] && !(float.TryParse(a[i], System.Globalization.CultureInfo.InvariantCulture, out var x) && float.TryParse(b[i], System.Globalization.CultureInfo.InvariantCulture, out var y) && MathF.Abs(x - y) < 3e-5f)) return $"{now} (was {kept})";
        return null;
    }

    private static void MouthsAndHoles(bool write) {
        var place = (nint*)NativeMemory.AllocZeroed(16);
        *place = (nint)NativeMemory.AllocZeroed(0x1000);   // (no camera)
        Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
        Headless.Around(Me);
        h = Headless.Start();
        foreach(var (name, value) in new (string, object)[] { ("MouthOpens", true), ("MouthJaw", 25f), ("ThroatOn", true), ("ThroatStrength", 1f), ("ThroatDepthFrom", .05f), ("ThroatDepthTo", .15f),
            ("PussyOpens", true), ("PussyStrength", 1f), ("ButtholeOpens", true), ("ButtholeStrength", .8f), ("PussyGapes", true), ("ButtholeGapes", false), ("HolesFit", true) }) h[name] = value;
        // (the time stands still, but each frame has taken as long)
        var clock = (Stopwatch)h.Get("clock")!;
        clock.Stop();
        h["lastDt"] = .05f;

        var now = MouthsNow();
        if(write) { File.WriteAllLines(MouthNumbers(), now); Console.WriteLine($"{now.Count} lines written"); }
        var kept = File.ReadAllLines(MouthNumbers());
        var off = now.Zip(kept, Off).OfType<string>().ToList();
        Check($"mouths and holes as before: {kept.Length} bones and spots", now.Count == kept.Length && off.Count == 0, $"{now.Count} lines, {off.Count} off: {string.Join("\n     ", off.Take(5))}");

        Case("where the middle of a mouth is, asked twice: only a question, the mouth stays open as it was posed (B7)", () => {
            var one = new Someone();
            for(var f = 0; f < 4; f++) { one.Frame(() => { Asks.In(one.Who, .04f); Asks.Mouths(); }); Asks.Drawn(); }
            var (open, game) = (Bones(one.Head), one.Told("").Count());
            string? kept = null;
            // (after it was posed, and before that in the next frame, the game not having posed it again)
            for(var next = 0; next < 2; next++) one.Frame(() => {
                var (first, second) = (Asks.Middle(one.Who), Asks.Middle(one.Who));
                kept += $"{AsWas(one.Head, open)} {first != null && first == second} ";
            }, posed: false);
            // (and posed again from there it's what it would have been without)
            for(var f = 0; f < 40; f++) { one.Frame(() => { Asks.In(one.Who, .04f); Asks.Mouths(); }, posed: false); Asks.Drawn(); }
            var paused = Bones(one.Head);
            for(var f = 0; f < 2; f++) { one.Frame(() => { Asks.In(one.Who, .04f); Asks.Mouths(); Asks.Middle(one.Who); }); }
            return (game > 20 && kept == "True True True True " && Off(string.Join(' ', paused.Select(b => b.Translation.Y)), string.Join(' ', Bones(one.Head).Select(b => b.Translation.Y))) == null, $"{game} {kept}");
        });
        Case("a face that stays as it is is worked out once, one that moves again", () => {
            var one = new Someone();
            object? Fit() { Asks.Middle(one.Who); return Headless.Field(Of("Rig"), "MouthFit")!.GetValue(Rig(one.Head)); }
            one.Frame(() => { Asks.In(one.Who, .04f); Asks.Mouths(); });
            var (first, again) = (Fit(), Fit());
            for(var i = 0; i < Bones(one.Head).Length; i++) one.Head.Pose->ModelPose.Data[i].Translation.Z += .01f;
            return (first != null && first == again && Fit() is { } moved && moved != first, first);
        });
        Case("a hole left alone after: closed again, unless somebody came in it - then it stays open", () => {
            var filled = new Someone();
            nint from = 0x40;
            h.Going("Dps", "dpsNow", [new object?[] { from, filled.Who, 0, null }]);
            double Open(Someone one, int which) => Asks.HoleOf(one.Who, which) is { } state ? (float)Headless.Field(state.GetType(), "Open")!.GetValue(state)! : -1;
            for(var f = 0; f < 20; f++) filled.Frame(() => { Asks.Hole(filled.Who, 0, .05f); Asks.Hole(filled.Who, 1, .05f); Asks.Holes(); });
            Asks.Came(from);
            filled.Frame(() => { Asks.Hole(filled.Who, 0, .05f); Asks.Holes(); });
            clock.Start(); System.Threading.Thread.Sleep(260); clock.Stop();
            for(var f = 0; f < 60; f++) filled.Frame(Asks.Holes);
            var (stays, closes) = (Open(filled, 0), Open(filled, 1));
            return (stays > .15 && closes < 0, $"{stays:0.00} {closes:0.00}");
        });
        Case("a stroke into your mouth: counted and heard, one sound at a time; a lick isn't counted", () => {
            foreach(var (name, value) in new (string, object)[] { ("StatsOn", true), ("StatSucksGiven", 0), ("BjSucks", true), ("BjGags", false), ("BjVolume", 1f), ("SoundDps", true), ("SoundDpsOthers", true) }) h[name] = value;
            var one = new Someone();
            int Count(string what) => Convert.ToInt32(Headless.Field(h.Settings.GetType(), what)!.GetValue(h.Settings));
            var queue = (ICollection)h.Get("soundPlayer.asked")!;
            var before = queue.Count;
            Headless.Around(Me);
            for(var i = 0; i < 40; i++) Call("mouthSounds.Stroke", one.Who, Me.Address, .6f, .05f);
            Call("mouthSounds.Update");
            var (sounds, sucks) = (queue.Count - before, Count("StatSucksGiven"));
            Call("mouthSounds.Lick", one.Who, Me.Address, .6f);
            Call("mouthSounds.Update");
            return (sounds == 1 && sucks == 40 && Count("StatSucksGiven") == 40, $"{sounds} sounds, {sucks} counted");
        });
        clock.Start();
    }
}
