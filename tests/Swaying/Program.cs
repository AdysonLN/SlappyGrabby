using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace GrabbySlappy.Tests;

// A body with a drink in it, a hand on something, both, or neither: who's posed, and with what (source/RpTipsyBody.cs, SurfaceBody.cs, RpDrunk.cs). And what a
// lean is worked out from, by itself (source/LeanMath.cs). The built GrabbySlappy.dll outside the game (tests/Contracts/Headless.cs), on people made
// up in tests/Leaning/Figure.cs.
//   dotnet run            today's Debug build, against stance.txt and swaying.txt, which are from before they were classes of their own
//   dotnet run -- write   writes both: only when a body's meant to stand otherwise
//   dotnet run -- frames <dll> <file> [fps]   two builds bone by bone (Frames.cs)
//   dotnet run -- show [<dll>]   the same (of another build), all bones to the bit: two builds that say the same pose the same
internal static partial class Program {
    private static int failed;
    private static Headless h = null!;
    private static readonly IPlayerCharacter Me = Headless.Someone("Testa Probe", 0, default), Pal = Headless.Someone("Proba Secunda", 2, default);
    private static readonly Vector3 Here = new(10, 2, 5);
    private static float Dt = 1 / 60f;
    private static int frame;
    private static double time;

    private static int Main(string[] args) {
        Headless.Load(args switch {
            ["show", var other] => other,
            ["frames", var other, ..] => other,
            ["surfaces-before", var before, _, _] => before,
            _ => Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll")
        });
        return Run(args);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(string[] args) {
        Figure.Answers();
        if(args is ["surfaces-before", _, var recording, var fileBefore]) return RecordedSurfaces(recording, fileBefore, true);
        if(args is ["surfaces", var folder, var reference]) return RecordedSurfaces(folder, reference, false);
        if(args is ["frames", _, var into, ..]) return Recorded(into, args.Length > 3 ? float.Parse(args[3], CultureInfo.InvariantCulture) : 60);
        var show = args is ["show", ..];
        List<string> worked = new(), stood = new();
        Worked(worked);
        foreach(var (what, does) in Cases) stood.AddRange(Stood(what, does, show));
        if(show) { foreach(var line in worked.Concat(stood)) Console.WriteLine(line); return 0; }
        foreach(var (name, now) in new[] { ("stance.txt", worked), ("swaying.txt", stood) }) {
            var file = Path.Combine(Headless.Meta("Here"), name);
            if(args is ["write"]) { File.WriteAllLines(file, now); continue; }
            var was = File.ReadAllLines(file);
            foreach(var (before, said) in was.Zip(now)) Check(said.Split(" | ")[0], Near(Compare(before), Compare(said)), $"{said}, and was {before}");
            Check("as many as are written down", was.Length == now.Count, $"{now.Count}, {was.Length} in {name}");
        }
        if(args is ["write"]) return 0;
        AtSurface(false);
        AtSurface(false, swayAfter: false, both: true);
        AtSurface(true);
        StrideAndKneel();
        HandOnWhileDown();
        RiseAtWall();
        KneesBack();
        TapHeel(false);
        TapHeel(true);
        LegHandles(10, .13f);
        LegHandles(-20, .05f);
        Who();
        SatDown();
        LinedUp(false);
        LinedUp(true);
        Leaves();
        Unpaired();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string saw = "") {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || saw == "" ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    // The feet now stay on their pins all the way down. Compare the same height and sway
    // above the hips, wherever the shins put them along the floor.
    private static string Compare(string line) {
        // The lean now takes its shape from the rig. Keep the checks on when it takes over and
        // releases the body. Stood checks the step and the wheel, AtSurface checks the bend.
        if(line.Contains(" | posed ") && Surface(line)) {
            var end = line.LastIndexOf(" | posed ", StringComparison.Ordinal) + " | posed ".Length;
            return line[..line.IndexOf(' ', end)];
        }
        if(!line.Contains(" | posed ") || line.Contains(" | posed none ") || line.Contains(" | posed 19 ")) return line;
        var parts = line.Split(' ');
        var at = parts.Length - Bones.Length;
        // APE takes the knee's way from the animation and toes. Keep the checks on both ankles.
        if(!line.StartsWith("drunk, crouched by hand, ", StringComparison.Ordinal))
            return string.Join(" ", parts[..(at + 4)].Concat(parts[(at + 5)..]));
        var depth = float.Parse(parts[at].Split(',')[2], CultureInfo.InvariantCulture);
        for(var i = at; i < at + 4; i++) {
            var xyz = parts[i].Split(',');
            parts[i] = $"{xyz[0]},{xyz[1]},{N(float.Parse(xyz[2], CultureInfo.InvariantCulture) - depth)}";
        }
        return string.Join(" ", parts[..(at + 4)]);
    }

    /// <summary>The same words, and no number off by more than the last place: another processor may round otherwise.</summary>
    private static bool Near(string a, string b) {
        string[] x = a.Split(' ', ','), y = b.Split(' ', ',');
        return x.Length == y.Length && x.Zip(y).All(p => p.First == p.Second || (float.TryParse(p.First, CultureInfo.InvariantCulture, out var m) &&
            float.TryParse(p.Second, CultureInfo.InvariantCulture, out var n) && MathF.Abs(m - n) < .0021f));
    }
    private static string N(float v) => FormattableString.Invariant($"{MathF.Round(v, 3) + 0f:0.000}");
    private static string N(Vector3 v) => $"{N(v.X)},{N(v.Y)},{N(v.Z)}";

    // ---------------------------------------------------------------- what a lean is worked out from

    private static object New(string type, params (string, object?)[] fields) => Headless.New(type, fields);
    /// <summary>One of its methods by name: in LeanMath, or in Plugin before that.</summary>
    private static object? Of(string name, object?[] args) {
        var on = new[] { Headless.Dll.GetType("GrabbySlappy.LeanMath"), Headless.PluginType }.Where(t => t != null).SelectMany(t => t!.GetMethods(Headless.Any)).Single(m => m.Name == name && m.IsStatic);
        var all = args.Concat(on.GetParameters().Skip(args.Length).Select(p => p.HasDefaultValue ? p.DefaultValue : null)).ToArray();
        for(var i = 0; i < args.Length; i++) all[i] = Fits(args[i], on.GetParameters()[i].ParameterType);
        var it = on.Invoke(null, all);
        for(var i = 0; i < args.Length; i++) args[i] = all[i];
        return it;
    }
    private static object? Fits(object? value, Type to) => to.IsByRef ? value : Headless.Fit(value, to);
    private static object? Of(string name, object? a) => Of(name, [a]);
    private static float F(object of, string field) => (float)(Headless.Field(of.GetType(), field)?.GetValue(of) ?? of.GetType().GetProperty(field, Headless.Any)!.GetValue(of)!);
    private static string Said(object it) => it switch {
        float f => N(f),
        Vector2 v => $"{N(v.X)},{N(v.Y)}",
        Vector3 v => N(v),
        Quaternion q => $"{N(q.X)},{N(q.Y)},{N(q.Z)},{N(q.W)}",
        _ when it.GetType().Name == "LeanBend" => $"down {N(F(it, "Down"))} kneel {N(F(it, "Kneel"))}",
        _ when it.GetType().Name == "LeanStance" => $"at {Said((Vector2)it.GetType().GetProperty("Step")!.GetValue(it)!)} round {N(F(it, "Yaw"))}",
        System.Runtime.CompilerServices.ITuple t => string.Join(" ", Enumerable.Range(0, t.Length).Select(i => Said(t[i]!))),
        _ => Convert.ToString(it, CultureInfo.InvariantCulture)!,
    };

    /// <summary>A body of that size as it stands, the arms hanging.</summary>
    private static object Base(float size) => New("LeanBase", ("Hips", new Vector3(0, .95f, 0) * size), ("Waist", new Vector3(0, .99f, -.005f) * size), ("Chest", new Vector3(0, 1.09f, -.01f) * size),
        ("Top", new Vector3(0, 1.22f, -.025f) * size), ("Pivot", new Vector3(0, .95f, 0) * size), ("Left", new Vector3(.14f, 1.34f, -.03f) * size), ("Right", new Vector3(-.14f, 1.34f, -.03f) * size),
        ("Heading", Quaternion.Identity), ("ArmLeft", .47f * size), ("ArmRight", .47f * size), ("Unit", size));

    private static void Worked(List<string> said) {
        void Says(string what, object it) => said.Add($"{what} | {Said(it)}");   // ("...": of the line before)
        Vector3 table = new(.15f, .92f, .60f), low = new(-.1f, .45f, .5f), wall = new(.1f, 1.45f, .7f), behind = new(.35f, 1f, -.4f), high = new(-.2f, 1.9f, .3f);
        var places = new (string Name, Vector3? Left, Vector3? Right)[] { ("a table", table, null), ("something low", null, low), ("a wall", wall, null), ("behind them", behind, null), ("up high", null, high), ("both hands on a table", table, table with { X = -.2f }), ("one low, one on a wall", low with { X = .2f }, wall with { X = -.2f }) };
        foreach(var size in new[] { 1f, .62f }) {
            var one = Base(size);
            var tall = size == 1 ? "" : ", small";
            foreach(var (name, left, right) in places) {
                var (l, r) = (left * size, right * size);
                var at = Of("LeanPlace", [one, l, r, 0f])!;
                Says($"where to stand for {name}{tall}", at);
                Says($"...crouched{tall}", Of("LeanPlace", [one, l, r, .5f, 20f])!);
                if((l ?? r) is { } wrist) {
                    Says($"how far round, how far off it, how far to go{tall}", ((float)Of("LeanPast", [one, l != null ? 0 : 1, wrist, at])!, (float)Of("LeanKeeps", [.2f, .3f, false, 1f])!, (float)Of("LeanGoes", [one, wrist, 0f])!));
                    Says($"up to it to do something{tall}", Of("LeanStands", [one, l, r, .4f])!);
                }
            }
        }
        foreach(var level in new[] { 0f, .2f, .5f, .9f, 1.2f, 2f }) Says($"a crouch of {N(level)}", (Of("LeanCrouch", level)!, (float)Of("LeanNoBow", level)!));
        var stance = Headless.Kind("LeanStance")!;
        object At(float x, float z, float yaw) => Activator.CreateInstance(stance, new Vector2(x, z), yaw)!;
        foreach(var on in new[] { true, false }) foreach(var may in new[] { .3f, -.2f, -.9f }) Says($"stopped at {N(may)}{(on ? ", a hand on it" : "")}", Of("LeanStop", [At(.2f, .6f, 10), new Vector2(0, 1), may, on])!);
        // (what's before them: a counter's front seen across its whole width, a post, nothing, themselves)
        Func<Vector3, bool> own = p => MathF.Abs(p.X) < .05f && p.Z < .15f;
        var front = Enumerable.Range(0, 100).Select(i => (Vector3?)new Vector3(i % 10 * .11f - .5f, .3f + i / 10 * .07f, .7f + (i % 10) * .012f)).ToArray();
        var post = Enumerable.Range(0, 12).Select(i => (Vector3?)new Vector3(.02f, .3f + i * .05f, .5f)).ToArray();
        foreach(var (name, seen) in new (string, Vector3?[])[] { ("a counter", front), ("a post", post), ("nothing", [null, null]), ("themselves", [new(0, 1, .12f)]) })
            foreach(var eye in new[] { new Vector3(0, 1.6f, -2), new Vector3(0, 1.6f, 4) }) Says($"the front of {name}, seen from {(eye.Z < 0 ? "behind them" : "over there")}", MathF.Min((float)Of("LeanFrontOf", [seen, new Vector3(0, .95f, 0), 0f, new Vector3(0, .9f, 1), eye, 1f, own])!, 99));
    }

    // ---------------------------------------------------------------- how they stand

    private static object Its(string part) => h.Its(part);
    /// <summary>A class has it by now, not Plugin.</summary>
    private static bool Own => Headless.Field(Headless.PluginType, "standing") != null;
    private static readonly string[] Bones = ["n_hara", "j_sebo_c", "j_kao", "j_te_l", "j_asi_b_l", "j_asi_d_l", "j_asi_d_r", "j_asi_e_r"];

    /// <summary>The seconds everyone's sway goes by.</summary>
    private static void Clock() {
        var set = false;
        foreach(var on in new[] { Its("standing"), Its("tipsiness"), h.Plugin }.Distinct())
            foreach(var f in on.GetType().GetFields(Headless.Any).Where(f => f.FieldType == typeof(Func<double>) && (f.Name.Contains("<sways>") || f.Name == "testClock"))) { f.SetValue(f.IsStatic ? null : on, () => time); set = true; }
        if(!set) throw new InvalidOperationException("the clock can't be set: in a build from before StandingBody, RpClock has to ask a field \"testClock\"");
    }

    /// <summary>How much there is in them now, as it's shown.</summary>
    private static void In(IPlayerCharacter who, float drunk, float high = 0, float wired = 0, bool walks = true) {
        var people = (IDictionary)h.Get("tipsiness.people|tipsies")!;
        var of = people.GetType().GetGenericArguments()[1];
        if(of.IsValueType) { people[who.Address] = Activator.CreateInstance(of, drunk, high, wired, 77, walks); return; }
        if(!people.Contains(who.Address)) people.Add(who.Address, Activator.CreateInstance(of, true));
        foreach(var (name, value) in new (string, object)[] { ("Drunk", drunk), ("High", high), ("Wired", wired), ("Seed", 77) }) Headless.Set(people[who.Address]!, name, value);
    }
    private static object Hand(int side, Vector3 at, Vector3 way, Vector3 wrist, params (string, object?)[] more) {
        var lean = New("LeanHand", [("At", at), ("Out", way), ("Wrist", wrist), ("Keep", .30f), .. more]);
        ((IDictionary)h.Get("leans.resting|leans")!)[Key(side)] = lean;
        return lean;
    }
    private static object Key(int side, IPlayerCharacter? who = null) => ((who ?? Me).Address, side);
    private static void OnTable(int side = 0) => Hand(side, Here + new Vector3(side == 0 ? .2f : -.2f, .86f, .95f), Vector3.UnitY, Here + new Vector3(side == 0 ? .2f : -.2f, .92f, .88f));
    private static void OnWall(int side = 0) => Hand(side, Here + new Vector3(.2f, 1.4f, .85f), -Vector3.UnitZ, Here + new Vector3(.2f, 1.34f, .80f));
    private static void LetGo() => h.Put("leans.resting|leans");
    private static unsafe void Sit(bool on) => ((Character*)Me.Address)->Mode = on ? CharacterModes.InPositionLoop : CharacterModes.Normal;
    private static void Level(float level) => h["standing.level|leanLevel"] = level;
    private static object Posed(nint who) => h.Call("crouching.PosedNow", who) is IEnumerable all ? all.Cast<int>().Count() : "none";

    private static readonly (string What, Action<int, Figure> Does)[] Cases = [
        ("neither", (_, _) => { }),
        ("sober, a hand on a table", (i, _) => { if(i == 0) OnTable(); }),
        ("sober, both on a table", (i, _) => { if(i == 0) { OnTable(); OnTable(1); } }),
        ("sober, a hand on a wall", (i, _) => { if(i == 0) OnWall(); }),
        ("drunk", (_, _) => In(Me, .9f)),
        ("more than drunk", (_, _) => In(Me, 1.8f)),
        ("high", (_, _) => In(Me, 0, .8f)),
        ("drunk, a hand on a table", (i, _) => { In(Me, .9f); if(i == 0) OnTable(); }),
        ("caffeine alone", (_, _) => In(Me, 0, 0, .9f)),
        ("caffeine and drink", (_, _) => In(Me, .7f, 0, .9f)),
        ("caffeine, a hand on a table", (i, _) => { In(Me, 0, 0, .9f); if(i == 0) OnTable(); }),
        ("caffeine, sat", (_, _) => { In(Me, 0, 0, .9f); Sit(true); }),
        ("drunk, sat down half way", (i, _) => { In(Me, .9f); Sit(i >= 60); }),
        ("drunk, crouched by hand", (i, _) => { In(Me, .9f); if(i == 0) h["crouching.yours"] = .5f; }),
        ("drunk till half way, then sober", (i, _) => In(Me, i < 60 ? .9f : 0)),
        ("a hand on a table, let go of", (i, _) => { if(i == 0) OnTable(); if(i == 60) LetGo(); }),
        ("a hand on a table, crouched there", (i, _) => { if(i == 0) OnTable(); Level(MathF.Min(i / 60f, .8f)); }),
        ("a hand on a wall, on the knees there", (i, _) => { if(i == 0) OnWall(); Level(MathF.Min(i / 40f, 1.2f)); }),
        ("a hand on a table, a foot put", (i, _) => { if(i == 0) OnTable(); if(i == 60) h["legPoses"] = new[] { New("LegPose", ("Foot", new Vector3(.12f, .05f, -.2f)), ("Yaw", 20f), ("Pitch", 10f), ("Knee", .3f)), New("LegPose", ("Foot", Vector3.Zero), ("Yaw", 0f), ("Pitch", 0f), ("Knee", 0f)) }; }),
        ("a hand on a table, crouched before", (i, _) => { if(i == 0) h["crouching.yours"] = .5f; if(i == 30) { OnTable(); h.Call("standing.FromCrouch|LeanFromCrouch"); } }),
        ("a hand on a table, the other pouring into something there", (i, _) => { if(i == 0) OnTable(); Reach(1, Here + new Vector3(-.2f, 1.0f, 1.25f)); }),
        ("drunk, in a kiss", (i, _) => { In(Me, .9f); if(i == 60) h.Put("kissing.kissWeight|kissWeight", Me.Address, 1f); }),
        ("drunk, a phone out", (i, _) => { In(Me, .9f); if(i == 60) h.Put("phoneBodies.holders|phoneWeight", Me.Address, 1f); }),
        ("drunk, moved to a kiss while leant", (i, _) => { In(Me, .9f); if(i == 0) OnTable(); if(i == 60) h.Put("kissing.kissWeight|kissWeight", Me.Address, 1f); }),
        ("drunk, and walking", (i, one) => { In(Me, 1f); one.Go(Here + new Vector3(0, 0, i * .02f)); }),
        ("a hand on a table, then walked off", (i, one) => { if(i == 0) OnTable(); if(i == 60) LetGo(); if(i > 60) one.Go(Here - new Vector3(0, 0, (i - 60) * .02f)); }),
        ("turned with a hand on a table", (i, one) => { if(i == 0) OnTable(); if(i is > 60 and <= 90) one.Go(Here, i - 60); }),
    ];
    private static void Reach(int side, Vector3 wrist) {
        if(Own) h.Call("standing.Reaches", Me.Address, side, wrist);
        else ((IDictionary)h.Get("rpReaches")!)[Key(side)] = (wrist, Environment.TickCount64);
    }

    private static void Start() {
        h = Headless.Start();
        Headless.Around(Me, Pal);
        Sit(false);
        (frame, time) = (1000, 5000);
        Clock();
        (h["lastDt"], h["leans.leanMe|leanMe"]) = (Dt, Me.Address);
    }

    /// <summary>A frame of it: the game poses them, then what comes before the hands and what comes after the kisses.</summary>
    private static void Step(Figure? one) {
        h["renderFrame"] = ++frame;
        time += Dt;
        h["lastDt"] = Dt;
        Headless.Dll.GetType("GrabbySlappy.Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
        one?.Stand();   // (null: the recorded animation is already on it)
        if(Own) h.Call("standing.Update");
        h.Call("crouchFrame.BeforeHands");
        h.Call("standing.PoseBeforeHands|TipsyBodies");
    }
    private static void After() => h.Call("standing.PoseLate|TipsyLate");

    private static bool Surface(string what) => what.Contains("on a table") || what.Contains("on a wall") || what.Contains("while leant");

    private static List<string> Stood(string what, Action<int, Figure> does, bool show) {
        Start();
        var one = new Figure(Me, Here, 1.04f);
        using var bits = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var pins = Bones[5..].Select(b => (Bone: b, At: one.At(b))).ToArray();
        var slip = 0f;
        var said = new List<string>();
        for(var i = 0; i < 160; i++) {
            does(i, one);
            Step(one);
            var posed = Posed(Me.Address);
            if(!show && what == "caffeine, sat" && i == 20) OneHeel(one);
            After();
            if(!show && Surface(what) && i is 20 or 159) {
                var hips = one.At("n_hara") - Here;
                var left = one.At("j_asi_d_l") - Here;
                var right = one.At("j_asi_d_r") - Here;
                if(i == 20 && !what.EndsWith("crouched before"))
                    Check($"{what}, one step under way", MathF.Max(left.Z, right.Z) > .1f && MathF.Min(left.Z, right.Z) < .02f);
                if(i == 159) {
                    var ok = what switch {
                        "a hand on a table, then walked off" => Vector3.Distance(hips, new(0, .988f, -1.98f)) < .002f,
                        "drunk, moved to a kiss while leant" => Vector3.Distance(hips, new(0, .988f, 0)) < .002f,
                        "a hand on a table, crouched there" => MathF.Abs(hips.Y - .5304f) < .002f,
                        "a hand on a table, crouched before" => MathF.Abs(hips.Y - .702f) < .002f,
                        "a hand on a wall, on the knees there" => MathF.Abs(hips.Y - .338f) < .002f,
                        "a hand on a table, a foot put" => left.Y > right.Y + .05f && left.Z < right.Z - .15f,
                        _ => hips.Z > .3f && left.Z > .3f && right.Z > .3f
                    };
                    Check($"{what}, settled", ok, $"hips {N(hips)}, feet {N(left)} {N(right)}");
                }
            }
            if(what == "drunk, crouched by hand")
                foreach(var (bone, at) in pins) slip = MathF.Max(slip, Vector3.Distance(at, one.At(bone)));
            one.Into(bits);
            if(i is 20 or 59 or 75 or 159) said.Add($"{what}, {i} | posed {posed} {string.Join(" ", Bones.Select(b => N(one.At(b) - Here)))}" + (show ? $" bits {Convert.ToHexString(bits.GetCurrentHash())[..16]}" : ""));
        }
        if(!show && what == "drunk, crouched by hand") Check("feet stay planted under the sway", slip <= .001f, $"{slip * 1000} mm");
        return said;
    }

    // ---------------------------------------------------------------- who's posed

    private static unsafe void OneHeel(Figure one) {
        var posed = h.Call("crouching.PosedNow", Me.Address) as HashSet<int>;
        var legs = posed?.Select(i => one.Pose->Skeleton->Bones[i].Name.String ?? string.Empty)
            .Where(name => name.StartsWith("j_asi_", StringComparison.Ordinal)).ToArray() ?? [];
        Check("sat down with caffeine, only the tapping leg is posed",
            one.At("j_asi_d_l").Y > one.At("j_asi_d_r").Y + .01f && legs.Length > 0 && legs.All(name => name.EndsWith("_l", StringComparison.Ordinal)),
            string.Join(", ", legs));
    }

    private static void Who() {
        Start();
        var one = new Figure(Me, Here);
        var other = new Figure(Pal, Here + new Vector3(3, 0, 0));
        void Both(int n) { for(var i = 0; i < n; i++) { Step(one); other.Stand(); h.Call("standing.PoseBeforeHands|TipsyBodies"); } }
        Both(5);
        Check("nobody drunk, nobody leaning: nobody's posed", Posed(Me.Address) is "none" && Posed(Pal.Address) is "none");
        In(Pal, .8f);
        Both(40);
        Check("the one who's drunk, not the other", Posed(Pal.Address) is int and > 10 && Posed(Me.Address) is "none", $"{Posed(Pal.Address)}, {Posed(Me.Address)}");
        OnTable();
        Both(40);
        Check("one leans, one's drunk: both of them", Posed(Pal.Address) is int and > 10 && Posed(Me.Address) is int and > 5, $"{Posed(Pal.Address)}, {Posed(Me.Address)}");
        LetGo();
        In(Pal, 0);
        // (they stay where they've stepped to till they walk off)
        for(var i = 0; i < 60; i++) { one.Go(Here - new Vector3(0, 0, i * .02f)); Both(1); }
        Both(200);
        Check("neither any more: nobody", Posed(Me.Address) is "none" or 0 && Posed(Pal.Address) is "none" or 0, $"{Posed(Pal.Address)}, {Posed(Me.Address)}");
    }

    /// <summary>Drunk, and another plugin has them in an animation it lines up: they stand as it has them, and sway again once it's over. A hand on a
    /// table meanwhile: leant there, but still.</summary>
    private static void LinedUp(bool leant) {
        Start();
        var one = new Figure(Me, Here);
        if(leant) OnTable();
        float Moves(int frames) {
            Vector3 low = new(99), high = new(-99);
            for(var i = 0; i < frames; i++) {
                In(Me, 1.8f, 0, .9f);
                Step(one);
                After();
                if(i < frames - 120) continue;
                (low, high) = (Vector3.Min(low, one.At("j_kao")), Vector3.Max(high, one.At("j_kao")));
            }
            return Vector3.Distance(low, high);
        }
        var before = Moves(240);
        (h["animationSync.animHeld"], h["animationSync.animHeldAt"]) = (new[] { Me.Address }, Environment.TickCount64 + 60000);
        var held = Moves(240);
        h["animationSync.animHeld"] = Array.Empty<nint>();
        var after = Moves(240);
        Check($"drunk{(leant ? ", a hand on a table" : "")}, in another plugin's animation: no sway till it's over", before > .01f && held < .0005f && after > .01f, $"the head goes {before * 1000:0.0}, {held * 1000:0.0}, {after * 1000:0.0} mm");
    }

    /// <summary>A hand on a table: read frame after frame, that leaves nothing for the garbage collector.</summary>
    private static void Leaves() {
        Start();
        var one = new Figure(Me, Here);
        OnTable();
        var on = Its("standing");
        var read = on.GetType().GetMethod("LeanBodiesRead", Headless.Any)!.CreateDelegate<Action>(on);
        // (asked who you are, the stand-in for the game's object leaves something itself)
        var around = on.GetType().GetFields(Headless.Any).Single(f => f.Name.Contains("<around>")).GetValue(on)!;
        nint me = Me.Address;
        Headless.Field(around.GetType(), "<Me>k__BackingField")!.SetValue(around, () => me);
        long left = 0;
        for(var i = 0; i < 300; i++) {
            Step(one);
            h["renderFrame"] = ++frame;
            var had = GC.GetAllocatedBytesForCurrentThread();
            read();
            if(i >= 100) left += GC.GetAllocatedBytesForCurrentThread() - had;
        }
        Check("a body that leans is read, and nothing's left behind", left == 0, $"{left / 200} bytes a frame");
    }

    /// <summary>A pair who's drunk, and then no pair any more but still there: it wears off them, as it does when they say they're sober.</summary>
    private static void Unpaired() {
        Start();
        float Drunk() {
            h["tipsiness.at"] = -1000.0;   // (two seconds since the last one)
            h.Call("tipsiness.Update");
            var people = (IDictionary)h.Get("tipsiness.people")!;
            return people[Pal.Address] is { } level ? (float)level.GetType().GetProperty("Drunk", Headless.Any)!.GetValue(level)! : 0;
        }
        h.Put("remotes", "somebody", Headless.New("RemotePlayer", ("Owner", Pal.Address), ("Drunk", 1f)));
        float drunk = 0;
        for(var i = 0; i < 60; i++) drunk = Drunk();
        h.Put("remotes");
        Headless.Answer("IClientState.IsGPosing", _ => true);
        float posing = 0;
        for(var i = 0; i < 100; i++) posing = Drunk();
        Headless.Answer("IClientState.IsGPosing", _ => false);
        Check("a copy stands in for them in GPose: as drunk as before once it's over", posing == drunk, $"{drunk}, {posing}");
        var next = Drunk();
        for(var i = 0; i < 100; i++) Drunk();
        Check("no pair any more: it wears off them, bit by bit", drunk > .9f && next > .8f && next < drunk && Drunk() == 0, $"{drunk}, {next}, {Drunk()}");
    }

    /// <summary>(UB15) Drunk, sat down: the hips and the legs noted as they were half way down, and from then on only the back's posed. Sat there they hardly
    /// move, and stay sat. And as they're left is as they're drawn.</summary>
    private static void SatDown() {
        Start();
        var one = new Figure(Me, Here);
        float most = 0, legs = 0;
        for(var i = 0; i < 240; i++) {
            In(Me, .9f);
            var down = .4f * Math.Clamp((i - 60) / 60f, 0, 1);
            Sit(i > 80);
            one.Lower = down + .00005f * MathF.Sin(i / 9f);
            Step(one);
            After();
            one.Drawn(Headless.Field(Headless.Dll.GetType("GrabbySlappy.Skeletons")!, "handBodies")!);
            if(i < 140) continue;
            most = MathF.Max(most, MathF.Abs(one.At("n_hara").Y - Here.Y - .95f + one.Lower));
            legs = MathF.Max(legs, MathF.Abs(one.At("j_asi_b_l").Y - Here.Y - .47f + one.Lower));
        }
        Sit(false);
        Check("drunk and sat down: the hips and the knees stay where the seat has them", most < .001f && legs < .001f, $"{most * 1000:0.0} and {legs * 1000:0.0} mm off");
    }
}
