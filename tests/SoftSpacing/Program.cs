using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy.Tests;

// A soft shaft keeps the spacing Customize+ gives its bones (source/SoftSpacing.cs, PR #95): out of a made-up profile, on a made-up body, through the built dll.
//   dotnet run            today's Debug build
internal static unsafe class Program {
    private static int failed;
    private static Headless h = null!;
    private static long ms = 1000;

    internal static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }
    internal static void Case(string what, Func<(bool Ok, object? Saw)> right) {
        try { var (ok, saw) = right(); Check(what, ok, saw); } catch(Exception ex) { Check(what, false, (ex.InnerException ?? ex).ToString()); }
    }

    private static Type Of(string type) => Headless.Dll.GetType("GrabbySlappy." + type, true)!;
    private static MethodInfo Method(Type of, string name) => of.GetMethod(name, Headless.Any)!;

    // ---- the profile

    private static string Bone(int k, Vector3 move, Vector3 turn = default, string more = "") => FormattableString.Invariant(
        $"\"iv_ochinko_{(char)('a' + k)}\":{{\"Translation\":{{\"X\":{move.X},\"Y\":{move.Y},\"Z\":{move.Z}}},\"Rotation\":{{\"X\":{turn.X},\"Y\":{turn.Y},\"Z\":{turn.Z}}},\"Scaling\":{{\"X\":1,\"Y\":1,\"Z\":1}}{more}}}");
    private static string Profile(params string[] bones) => $"{{\"Bones\":{{\"j_kosi\":{{\"Translation\":{{\"X\":0.5,\"Y\":0,\"Z\":0}}}}{string.Concat(bones.Select(b => "," + b))}}}}}";
    private static Vector3[]? Offsets(string json, out string said) {
        object?[] args = [json, Built.ShaftNames, null];
        var moves = (Vector3[]?)Method(Of("SoftProfile"), "Offsets").Invoke(null, args);
        said = (string)args[2]!;
        return moves;
    }
    private static bool Near(Vector3 a, Vector3 b, float within = 1e-5f) => Vector3.Distance(a, b) < within;
    private static bool Near(Vector3[] a, Vector3[] b, float within = 1e-5f) => a.Length == b.Length && a.Zip(b).All(p => Near(p.First, p.Second, within));

    /// <summary>Apart by 1 cm more each, and all of it a little up.</summary>
    private static readonly Vector3[] Spaced = Enumerable.Range(0, 6).Select(k => new Vector3(0, 0.004f, 0.01f * k)).ToArray();

    // ---- on a body

    private static hkaPose* PoseOf(nint actor) => Built.Its;
    private static object New(object? body = null) {
        var of = Of("SoftSpacing");
        body ??= Headless.New("Body");
        var bodyOf = System.Linq.Expressions.Expression.Lambda(typeof(Func<,>).MakeGenericType(typeof(nint), body.GetType()),
            System.Linq.Expressions.Expression.Constant(body), System.Linq.Expressions.Expression.Parameter(typeof(nint))).Compile();
        var poseOf = Delegate.CreateDelegate(of.GetNestedType("PoseOf", Headless.Any)!, typeof(Program).GetMethod(nameof(PoseOf), Headless.Any)!);
        return of.GetConstructors(Headless.Any).Single(c => !c.IsStatic).Invoke([null, Built.ShaftNames, poseOf, bodyOf, (Func<long>)(() => ms)]);
    }
    private static void Do(object on, string what, params object?[] args) => Method(on.GetType(), what).Invoke(on, args);
    private static void Put(object on, Vector3[]? its, string? pair, float length, float eased, int frame) => Do(on, "Put", (nint)1, Built.Ptr, its, pair, length, eased, frame);

    /// <summary>Customize+, after us: each bone moved by its offset, turned with it.</summary>
    private static void Customize(Vector3[] moves) {
        for(var k = 0; k < 6; k++) {
            var bone = Built.Its->ModelPose.Data + Built.First + k;
            var by = Vector3.Transform(moves[k], new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
            bone->Translation.X += by.X; bone->Translation.Y += by.Y; bone->Translation.Z += by.Z;
        }
    }

    /// <summary>Soft: each stretch so much shorter, then all of it turned down at its base, after what's done in between.</summary>
    private static readonly Quaternion Down = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 80 * MathF.PI / 180);
    private static Vector3[] Shorter(float length) => Enumerable.Range(0, 6).Select(k => new Vector3(0, 0, 0.024f * k * length)).ToArray();
    private static void Soft(float length, Action between) {
        Built.Pose();
        for(var k = 0; k < 6; k++) Built.Its->ModelPose.Data[Built.First + k].Translation.Z = 0.1f + 0.024f * k * length;
        between();
        for(var k = 0; k < 6; k++) {
            var bone = Built.Its->ModelPose.Data + Built.First + k;
            var at = new Vector3(0, 1, 0.1f) + Vector3.Transform(new Vector3(bone->Translation.X, bone->Translation.Y - 1, bone->Translation.Z - 0.1f), Down);
            (bone->Translation.X, bone->Translation.Y, bone->Translation.Z) = (at.X, at.Y, at.Z);
            (bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W) = (Down.X, Down.Y, Down.Z, Down.W);
        }
    }
    /// <summary>Its joints off its base, turned back up.</summary>
    private static Vector3[] Straight() => Built.Shaft().Select(p => Vector3.Transform(p - new Vector3(0, 1, 0.1f), Quaternion.Conjugate(Down))).ToArray();
    /// <summary>What it should be drawn as: the shape it has hard, with its spacing, as much shorter; moved as a whole as much as ever.</summary>
    private static Vector3[] Right(float length) => Enumerable.Range(0, 6).Select(k => new Vector3(0, 0.004f, (0.024f + 0.01f) * k * length)).ToArray();

    private static int Main() {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));

        Case("a profile's offsets, those of the shaft's bones only", () => {
            var moves = Offsets(Profile(Bone(1, new(0, 0.01f, 0)), Bone(5, new(0.02f, 0, -0.03f))), out _);
            return (moves != null && Near(moves, [default, new(0, 0.01f, 0), default, default, default, new(0.02f, 0, -0.03f)]), moves == null ? "none" : string.Join(' ', moves));
        });
        Case("...an offset and a turn on one bone: turned with it, yaw first of the numbers", () => {
            var yaw = Offsets(Profile(Bone(2, new(0, 0, 0.01f), new(90, 0, 0))), out _);
            var pitch = Offsets(Profile(Bone(2, new(0, 0, 0.01f), new(0, 90, 0))), out _);
            return (Near(yaw![2], new(0.01f, 0, 0)) && Near(pitch![2], new(0, -0.01f, 0)), $"{yaw[2]} {pitch![2]}");
        });
        Case("...none, handed on to the next bones, too far, or no profile at all: left alone, and said why", () => {
            string[] said = new string[5];
            var none = new[] { Profile(), Profile(Bone(0, new(0.01f, 0, 0), default, ",\"PropagateScale\":true")), Profile(Bone(0, new(1, 0, 0))), "{\"Bones\":[]}", "[]" }
                .Select((json, i) => Offsets(json, out said[i]) == null).ToArray();
            return (none.All(n => n) && said.All(s => s.Length > 0) && said[..3].Distinct().Count() == 3, string.Join(" | ", said));
        });
        Case("carried along the shaft: the first whole, what's between them as much shorter", () => {
            var by = (Vector3[]?)Method(Of("SoftSpacing"), "Carried").Invoke(null, [Spaced, Enumerable.Repeat(Quaternion.Identity, 6).ToArray(), 0.5f]);
            var far = Method(Of("SoftSpacing"), "Carried").Invoke(null, [Spaced.Select((s, k) => s + Vector3.UnitX * 0.2f * k).ToArray(), Enumerable.Repeat(Quaternion.Identity, 6).ToArray(), 0.5f]);
            return (by != null && Near(by, Enumerable.Range(0, 6).Select(k => new Vector3(0, 0.004f, 0.005f * k)).ToArray()) && far == null, by == null ? "none" : string.Join(' ', by));
        });

        // ---- which profile, and when it's read
        Case("the profile: read when it's another one or every 5 s, kept between areas, gone with Customize+", () => {
            var (reads, there, which, json) = (0, true, new Guid(1, 0, 0, new byte[8]), Profile(Bone(1, new(0, 0.01f, 0))));
            int? version = 6;
            var its = Activator.CreateInstance(Of("SoftProfile"), Headless.Any, null, [Built.ShaftNames, (Func<int?>)(() => version), (Func<int, Guid?>)(i => i is 0 or 201 && there ? which : null), (Func<Guid, string?>)(_ => { reads++; return json; })], null)!;
            void Look(bool on, int? self, long now, Func<int?>? copy = null) => Do(its, "Look", on, self, copy, now);
            object? Has(string what) => its.GetType().GetProperty(what, Headless.Any)!.GetValue(its);
            var wrong = "";
            void Is(string what, bool so) { if(!so) wrong += $" {what} ({reads}, {Has("Said")});"; }
            Look(false, 0, 1000); Is("off", Has("Moves") == null && reads == 0);
            Look(true, 0, 2000); Is("on", Has("Moves") != null && reads == 1 && (int)Has("Shown")! == 0);
            Look(true, 0, 2500); Look(true, 0, 3100); Is("same one", reads == 1);
            Look(true, 0, 7200); Is("changed in its window", reads == 2);
            which = new Guid(2, 0, 0, new byte[8]); Look(true, 0, 8300); Is("another", reads == 3);
            Look(true, null, 9400); Is("between areas", Has("Moves") != null);
            Look(true, 0, 9500, () => 201); Is("GPose at once", (int)Has("Shown")! == 201);
            Look(true, 0, 10600, () => 202); Is("a copy without it", (int)Has("Shown")! == -1 && Has("Moves") != null);
            version = 7; Look(true, 0, 11700, () => 201); Is("another Customize+", Has("Moves") == null);
            version = null; Look(true, 0, 12800); Is("no Customize+", Has("Moves") == null);
            version = 6; Look(true, 0, 13900); Is("back", Has("Moves") != null);
            there = false; Look(true, 0, 15000); Is("none on", Has("Moves") == null);
            there = true; json = "{"; Look(true, 0, 16100); Is("broken", Has("Moves") == null);
            Look(false, 0, 16200); Is("off again", Has("Moves") == null);
            return (wrong.Length == 0, wrong);
        });

        // ---- on a body
        h = Built.Begin();
        Case("soft and hanging, Customize+ after it: drawn with the spacing it has hard, as much shorter", () => {
            var on = New();
            Soft(0.6f, () => Put(on, Spaced, null, 0.6f, 1, 1));
            Do(on, "TakeOff");
            Customize(Spaced);
            Do(on, "AsDrawn", 1);
            return (Near(Straight(), Right(0.6f), 1e-4f), string.Join(' ', Straight()));
        });
        Case("...half soft: half of it from here, half Customize+'s own", () => {
            var on = New();
            Soft(0.8f, () => Put(on, Spaced, null, 0.8f, 0.5f, 1));
            Do(on, "TakeOff");
            Customize(Spaced);
            var right = Enumerable.Range(0, 6).Select(k => new Vector3(0, 0.004f, 0.024f * k * 0.8f + 0.01f * k * 0.9f)).ToArray();
            return (Near(Straight(), right, 1e-4f), string.Join(' ', Straight()));
        });
        Case("a pair's: measured in one frame, kept from the next, not a frame later than that", () => {
            var on = New();
            var seen = new bool[3];
            for(var f = 1; f <= 3; f++) {
                var frame = f == 3 ? 9 : f;
                Soft(0.6f, () => Put(on, null, "PAIR", 0.6f, 1, frame));
                Do(on, "TakeOff");
                Customize(Spaced);
                seen[f - 1] = Near(Straight(), Right(0.6f), 1e-4f);
                Do(on, "AsDrawn", frame);
            }
            return (!seen[0] && seen[1] && !seen[2], string.Join(' ', seen));
        });
        Case("...one who isn't moved by Customize+: as it was", () => {
            var on = New();
            for(var f = 1; f <= 3; f++) { Soft(0.6f, () => Put(on, null, "PAIR", 0.6f, 1, f)); Do(on, "TakeOff"); Do(on, "AsDrawn", f); }
            return (Near(Straight(), Shorter(0.6f), 1e-4f), string.Join(' ', Straight()));
        });
        Case("not taken off in a frame (its step failed): left alone for 3 s, then on again", () => {
            var on = New();
            var plain = Shorter(0.6f);
            Soft(0.6f, () => Put(on, Spaced, null, 0.6f, 1, 1));
            Do(on, "Over");
            ms += 100;
            Soft(0.6f, () => Put(on, Spaced, null, 0.6f, 1, 2));
            Do(on, "TakeOff");
            var still = Near(Straight(), plain, 1e-4f);
            Do(on, "AsDrawn", 2);
            ms += 3100;
            Soft(0.6f, () => Put(on, Spaced, null, 0.6f, 1, 3));
            var again = Near(Straight(), Right(0.6f), 1e-4f);
            Do(on, "Over");
            return (still && again, $"{still} {again}");
        });

        // ---- said to pairs, and heard
        Case("\"pst\": said only with the setting on and a profile that moves the shaft, and never in a preset", () => {
            var json = Profile(Bone(1, new(0, 0.01f, 0)));
            Headless.Plugins(new() { ["General"] = _ => (6, 0), ["Profile"] = args => args[0] is Guid ? (0, (string?)json) : (0, (Guid?)new Guid(1, 0, 0, new byte[8])) });
            h.Call("SoftProfileUpdate");
            var off = (string)h.Call("SoftSpacingState")!;
            h.Setting("PenisSoftTransfer", true);
            h.Call("SoftProfileUpdate");
            var on = (string)h.Call("SoftSpacingState")!;
            Headless.Plugins(null);
            var preset = ((System.Collections.IEnumerable)Headless.Field(Headless.PluginType, "DpsPresetFields")!.GetValue(null)!).Cast<object>().Any(f => f.ToString()!.Contains("PenisSoftTransfer"));
            return (off == "" && on == ",\"pst\":1" && !preset, $"'{off}' '{on}' {preset}");
        });
        Case("...heard: 1 with a softness, nothing else", () => {
            bool Heard(string json) {
                var remote = Headless.New("RemotePlayer");
                h.Call("ReceivePenisSoft", remote, JsonDocument.Parse(json).RootElement);
                return (bool)Headless.Field(remote.GetType(), "PenisSoftTransfer")!.GetValue(remote)!;
            }
            const string Pd = "\"pd\":[1,1,0,0,0,1,60,80,1,60,0,0]";
            var yes = Heard($"{{\"ps\":0.5,{Pd},\"pst\":1}}");
            var no = new[] { $"{{\"ps\":0.5,{Pd}}}", $"{{{Pd},\"pst\":1}}", $"{{\"ps\":0.5,{Pd},\"pst\":0}}", $"{{\"ps\":0.5,{Pd},\"pst\":\"1\"}}", $"{{\"ps\":0.5,{Pd},\"pst\":[1]}}" }.Select(Heard).ToArray();
            return (yes && !no.Any(n => n), $"{yes} {string.Join(' ', no)}");
        });
        Case("the settings' defaults: off", () => ((bool)Headless.Field(Headless.SettingsType, "PenisSoftTransfer")!.GetValue(Activator.CreateInstance(Headless.SettingsType))! == false, null));

        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
