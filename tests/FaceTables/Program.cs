using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GrabbySlappy.Tests;

// Every pose a face is made of: as many bones as it had and the same numbers (tables.txt), and nothing in it that no face could wear.
// They're looked for by name in the whole dll, wherever they stand.
//   dotnet run               today's Debug build
//   dotnet run -- <dll>      another one
//   dotnet run -- write      tables.txt anew, for a pose that was meant to change
internal static class Program {
    private static int failed;

    private static void Check(string what, bool right, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private readonly record struct Bone(string Name, Vector3 Move, Quaternion Turn, Vector3 Size);

    private static object? Get(object of, string name) => of.GetType().GetProperty(name, Headless.Any)!.GetValue(of);

    private static Bone[] Read(object pose) => [.. ((IEnumerable)pose).Cast<object>().Select(d =>
        new Bone((string)Get(d, "Bone")!, (Vector3)Get(d, "Move")!, (Quaternion)Get(d, "Turn")!, (Vector3)Get(d, "Size")!))];

    private static uint Bits(float x) => BitConverter.SingleToUInt32Bits(x);

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    /// <summary>To the last bit.</summary>
    private static string Hash(Bone[] pose) => Hash(string.Join(";", pose.Select(b =>
        $"{b.Name} {Bits(b.Move.X):X} {Bits(b.Move.Y):X} {Bits(b.Move.Z):X} {Bits(b.Turn.X):X} {Bits(b.Turn.Y):X} {Bits(b.Turn.Z):X} {Bits(b.Turn.W):X} {Bits(b.Size.X):X} {Bits(b.Size.Y):X} {Bits(b.Size.Z):X}")));

    /// <summary>What no face could wear.</summary>
    private static string? Wrong(Bone[] pose) {
        var seen = new HashSet<string>();
        foreach(var b in pose) {
            if(b.Name == null || !Regex.IsMatch(b.Name, "^j_(ago|f_[a-z]+(_?[0-9]{2}[a-z]*)?(_[lr])?)$")) return $"no bone of a face: {b.Name}";
            if(!seen.Add(b.Name)) return $"{b.Name} twice";
            if(!float.IsFinite(b.Move.LengthSquared()) || b.Move.Length() > .05f) return $"{b.Name} moved by {b.Move}";
            if(!(MathF.Abs(b.Turn.Length() - 1) < .001f)) return $"{b.Name} turned by {b.Turn}";
            if(!(Vector3.Min(b.Size, new(.3f)) == new Vector3(.3f) && Vector3.Max(b.Size, new(3)) == new Vector3(3))) return $"{b.Name} sized {b.Size}";
        }
        return null;
    }

    private static int Main(string[] args) {
        var write = args is ["write"];
        Headless.Load(args.Length > 0 && !write ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        var types = Headless.Dll.GetTypes().Where(t => !t.ContainsGenericParameters).ToArray();
        static bool Pose(Type t) => t.IsArray && t.GetElementType()!.Name == "FaceDelta";
        object Lazy(string name) => types.SelectMany(t => t.GetFields(Headless.Any | BindingFlags.DeclaredOnly)).Single(f => f.IsStatic && f.Name == name && f.FieldType.Name.StartsWith("Lazy")).GetValue(null)!;

        _ = Headless.Start();
        var (looks, previews) = (Lazy("IdleLooks"), Lazy("Previews"));
        Check("a load makes none of the faces put together from the poses", Get(looks, "IsValueCreated") is false && Get(previews, "IsValueCreated") is false);

        // ---- the poses themselves
        var tables = new SortedDictionary<string, Bone[]>(StringComparer.Ordinal);
        foreach(var type in types) {
            foreach(var f in type.GetFields(Headless.Any | BindingFlags.DeclaredOnly))
                if(f.IsStatic && Pose(f.FieldType) && (f.Name.StartsWith("Face") || type.Name == "IdleLids")) tables.Add(type.Name == "IdleLids" ? $"IdleLids.{f.Name}" : f.Name, Read(f.GetValue(null)!));
            if(type.Name == "IdlePose")
                foreach(var m in type.GetMethods(Headless.Any | BindingFlags.DeclaredOnly))
                    if(Pose(m.ReturnType) && m.GetParameters().Length == 0) tables.Add($"IdlePose.{m.Name}", Read(m.Invoke(null, null)!));
        }
        var now = tables.Select(t => $"{t.Key} {t.Value.Length} {Hash(t.Value)}").ToArray();
        var file = Path.Combine(Headless.Meta("Here"), "tables.txt");
        if(write) { File.WriteAllLines(file, now); Console.WriteLine($"{now.Length} written"); return 0; }
        var was = File.ReadAllLines(file);
        Check($"{was.Length} poses, each with the bones and the numbers it had", was.SequenceEqual(now), string.Join("; ", was.Except(now).Select(l => "was " + l).Concat(now.Except(was).Select(l => "is " + l))));
        var bad = tables.Select(t => (t.Key, Is: Wrong(t.Value))).Where(t => t.Is != null).Select(t => $"{t.Key}: {t.Is}").ToArray();
        Check("...and nothing in one that no face could wear", bad.Length == 0, string.Join("; ", bad));

        // ---- the faces put together from them
        var clock = Stopwatch.GetTimestamp();
        var idle = ((IDictionary)Get(looks, "Value")!).Values.Cast<object>().ToArray();
        var dps = ((IEnumerable)Get(previews, "Value")!).Cast<object>().ToArray();
        Console.WriteLine($"    the faces put together, uncompiled code and all: {Stopwatch.GetElapsedTime(clock).TotalMilliseconds:0.0} ms");
        var odd = new List<string>();
        foreach(var style in idle.Select(l => Get(l, "Style")!).Concat(dps)) {
            var (name, face, preview) = ((string)Get(style, "Name")!, Read(Get(style, "Face")!), Get(style, "Preview")!);
            var accent = Read(Get(preview, "Accent")!);
            if(face.Length == 0) odd.Add($"{name} is empty");
            if(!face.Select(b => b.Name).SequenceEqual(accent.Select(b => b.Name)) || ((Array)Get(preview, "Regions")!).Length != face.Length) odd.Add($"{name}: its two poses don't go together");
            if((Wrong(face) ?? Wrong(accent)) is { } wrong) odd.Add($"{name}: {wrong}");
        }
        foreach(var look in idle) if((float)Get(look, "Seconds")! is not (> 0 and < 60)) odd.Add($"{Get(Get(look, "Style")!, "Name")} takes {Get(look, "Seconds")} s");
        Check($"{idle.Length} idle faces and {dps.Length} of a DPS: two poses of the same bones each, that a face could wear", idle.Length > 0 && dps.Length > 0 && odd.Count == 0, string.Join("; ", odd));

        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }
}