using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy.Tests;

// Two builds on the same moves, frame by frame:
//   dotnet run -- frames <dll> <new file> [fps]   every bone of every frame of what's below
//   dotnet run -- limp <dll> <new file> [fps]   only what hangs or lies limp (LimpMoves.cs)
//   dotnet run -- against <old file> <new file>   how far apart they are: legs, back and head, arms, lips
internal static unsafe partial class Program {
    private static BinaryWriter? frames;

    private static void Scene(string name) { frames?.Write((byte)1); frames?.Write(name); }

    private static void Record(params Figure[] who) {
        if(frames == null) return;
        frames.Write((byte)0);
        frames.Write(who.Length);
        foreach(var one in who) one.Into(frames);
    }

    private static int Recorded(string file, float fps, bool late = false, bool limp = false) {
        Dt = 1 / fps;
        using(frames = new BinaryWriter(File.Create(file))) {
            if(late) { bits = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256); LateBody(); return 0; }
            Limps();
            if(limp) return 0;
            Leans(true);
            foreach(var (name, play) in new (string, Action)[] { ("wheel", Wheel), ("squat", SquatWidth), ("kiss height", KissHeight), ("wheel height", WheelHeight), ("wheel from a reach", WheelFromReach),
                ("wheel up from the knees", WheelUpFromKnees), ("run from a kneel", RunFromKneel), ("knees from a reach", KneesFromAReach), ("a stride knelt", StrideWhileKnelt),
                ("holding", KissWhileHolding), ("a hand dragged", HandDrag), ("a lick swayed", LickSway), ("let go on the way out", LetGoOnTheWayOut), ("drawn lower", DrawnLower) }) {
                Scene(name);
                play();
            }
            Moving();
        }
        return 0;
    }

    /// <summary>Leans that come, move about and go again, on bodies of every size.</summary>
    private static void Moving() {
        var random = new Random(11);
        float R(float a, float b) => a + (b - a) * random.NextSingle();
        var count = (int)(3 / Dt);
        for(var n = 0; n < 48; n++) {
            var size = new[] { .84f, 1, 1.16f }[(n / 6 + n) % 3];
            var kind = n % 6;
            // (a kiss without legs, with them, half a one, a lick, a bob, a grab)
            Scene($"{new[] { "leant", "with the legs", "less", "a lick", "a bob", "a grab" }[kind]}, size {size:0.00}, {n}");
            var two = new Two(size, 1);
            two.Mine.Uneven = n % 4 == 3 ? .012f : 0;
            Vector3 from, to;
            if(kind is 0 or 2) (from, to) = (new(R(-.12f, .12f), R(1.2f, 1.5f), R(.12f, .34f)), new(R(-.12f, .12f), R(1.2f, 1.5f), R(.12f, .34f)));
            else if(kind == 3) (from, to) = (new(R(-.04f, .04f), R(.72f, .95f), R(.42f, .56f)), new(R(-.04f, .04f), R(.72f, .95f), R(.42f, .56f)));
            else (from, to) = (new(R(-.15f, .15f), R(.5f, 1.35f), R(.3f, .5f)), new(R(-.15f, .15f), R(.5f, 1.35f), R(.3f, .5f)));
            var facing = Vector3.Normalize(new(R(-.5f, .5f), R(-.4f, .4f), -1));
            var hold = kind == 5 ? Headless.New("HandHold", ("Actor", Pal.Address), ("Zone", -1)) : null;
            var body = h.Call("HandBody", Me.Address)!;
            var pose = Pointer.Box(two.Mine.Pose, typeof(hkaPose*));
            var hands = (Array)h.Get(Headless.OwnHands)!;
            if(hold != null) { h["GrabCrouchOn"] = true; hands.SetValue(hold, n / 6 % 2); }
            // (one jump on the way, let go before the end: every third halfway in)
            two.Go(count, t => {
                var time = t.Time;
                var at = Vector3.Lerp(from, to, .5f - .5f * MathF.Cos(time * 1.7f)) * size;
                if(time > 1.6f) at += new Vector3(.02f, -.03f, 0) * size;
                var gone = n % 3 == 2 ? .35f : 2.2f;
                var w = Math.Clamp(MathF.Min(time * 2.2f, 1 - (time - gone) * 2.5f), 0, 1);
                if(hold != null) {
                    if(w <= 0 && time > gone) hands.SetValue(null, n / 6 % 2);
                    else Headless.Set(hold, "SurfaceWorld", Here + at);
                    h.Call("stances.HandsLegs", Me.Address, body, pose, hands, Here, Quaternion.Identity, Vector3.One);
                }
                if(kind == 5 || w <= 0) { h.Call("KissStancesHold|stances.KissStancesHold"); return; }
                var s = .5f - .5f * MathF.Cos(time * 5);
                t.Lean(kind switch {
                    0 => new(Here + at, facing, w, new(10 * MathF.Sin(time * 3), 6 * MathF.Cos(time * 2)), Legs: false),
                    1 => new(Here + at, facing, w, new(8 * MathF.Sin(time * 3), 0)),
                    2 => new(Here + at, facing, w, Amount: .6f, Legs: false),
                    3 => new(Here + at, -Vector3.UnitZ, w, Lick: true, LegsAt: Here + at, Paced: true, Nod: Vector3.UnitY * ((s - .5f) * .02f), Sway: (2 * s - 1) * 1.5f, Fresh: t.Frame == 0),
                    _ => new(Here + at, facing, w, LegsAt: Here + at, Paced: true, Stroke: facing * (.05f * MathF.Sin(time * 4)), Legs: n % 12 < 6),
                });
            });
        }
    }

    /// <summary>Legs drawn lower than they're left, as a plugin that makes them longer has it.</summary>
    private static void DrawnLower() {
        foreach(var level in new[] { .8f, 1.4f }) {
            var two = new Two();
            var legs = h.Call("BodyFor", Me.Address)!;
            legs = Headless.Field(legs.GetType(), "Legs")!.GetValue(legs)!;
            void Told(string what, params object[] args) => legs.GetType().GetMethod(what, Headless.Any)!.Invoke(legs, args);
            var random = new Random(4);
            two.Go(5 * (int)(1 / Dt), t => {
                // (a lower ankle, a knee half as much, some noise; not known in every frame)
                if(t.Frame > 0 && random.Next(9) > 0) {
                    Told("Left", t.Mine.Drawn(_ => 0), h.Get("renderFrame")!);
                    var by = .02f + .004f * random.NextSingle();
                    Told("Drawn", (object)t.Mine.Drawn(b => b.StartsWith("j_asi_d") ? by : b.StartsWith("j_asi_b") ? .6f * by : 0));
                }
                var on = t.Time is > .3f and < 3f ? level : 0;
                Crouch(on);
                h.Call("stances.LegsByHand", t.Mine.Address, on, false);
            });
        }
    }

    private static readonly (string What, Func<string, bool> Has)[] Parts = [
        ("legs", b => b is "n_hara" or "j_kosi" || b.StartsWith("j_asi_")), ("back and head", b => b.StartsWith("j_sebo_") || b is "j_kubi" or "j_kao"),
        ("arms", b => b.StartsWith("j_sako_") || b.StartsWith("j_ude_") || b.StartsWith("j_te_") || b[^4..] is "_a_l" or "_a_r"), ("lips", b => b.StartsWith("j_f_"))];

    private static int Against(string before, string now) {
        using BinaryReader a = new(File.OpenRead(before)), b = new(File.OpenRead(now));
        var scene = "";
        var worst = new Dictionary<string, (float Mm, float Degrees, int Off, int All, string Where, float StepOld, float StepNew)>();
        var order = new List<string>();
        Dictionary<string, (Vector3 At, Quaternion Turn)> lastA = [], lastB = [];
        var frame = 0;
        while(a.BaseStream.Position < a.BaseStream.Length) {
            var mark = a.ReadByte();
            if(b.ReadByte() != mark) throw new InvalidDataException("not the same moves");
            if(mark == 1) {
                scene = a.ReadString();
                if(b.ReadString() != scene) throw new InvalidDataException("not the same scenes");
                (lastA, lastB, frame) = ([], [], 0);
                continue;
            }
            if(mark == 2) { (lastA, lastB, frame) = ([], [], 0); continue; }
            var people = a.ReadInt32();
            b.ReadInt32();
            frame++;
            for(var p = 0; p < people; p++) {
                var bones = a.ReadInt32();
                b.ReadInt32();
                for(var i = 0; i < bones; i++) {
                    var name = a.ReadString();
                    b.ReadString();
                    var (was, wasTurn) = Bone(a);
                    var (at, turn) = Bone(b);
                    var part = Parts.FirstOrDefault(x => x.Has(name)).What;
                    if(part == null) continue;
                    if(!float.IsFinite(was.LengthSquared() + wasTurn.LengthSquared()) && !float.IsFinite(at.LengthSquared() + turn.LengthSquared())) continue;
                    var key = $"{scene}: {part}";
                    if(!worst.TryGetValue(key, out var w)) order.Add(key);
                    var mm = Vector3.Distance(was, at) * 1000;
                    var degrees = 2 * MathF.Asin(MathF.Min(1, .5f * MathF.Min((wasTurn - turn).Length(), (wasTurn + turn).Length()))) * 360 / MathF.PI;
                    if(!float.IsFinite(mm + degrees)) mm = float.PositiveInfinity;
                    w.All++;
                    if(mm > 1 || degrees > .25f) w.Off++;
                    if(mm > w.Mm) (w.Mm, w.Where) = (mm, $"{name}, {(p == 0 ? "" : "the other, ")}frame {frame}");
                    w.Degrees = MathF.Max(w.Degrees, degrees);
                    var id = $"{p} {name}";
                    if(lastA.TryGetValue(id, out var la)) (w.StepOld, w.StepNew) = (MathF.Max(w.StepOld, Vector3.Distance(la.At, was) * 1000), MathF.Max(w.StepNew, Vector3.Distance(lastB[id].At, at) * 1000));
                    (lastA[id], lastB[id]) = ((was, wasTurn), (at, turn));
                    worst[key] = w;
                }
            }
        }
        if(b.BaseStream.Position != b.BaseStream.Length) throw new InvalidDataException("more moves in the new file");
        foreach(var key in order) {
            var w = worst[key];
            if(w.Mm > .05f || w.Degrees > .05f)
                Console.WriteLine(FormattableString.Invariant($"{key}: {w.Mm:0.00} mm, {w.Degrees:0.00} degrees at most ({w.Where}); past 1 mm or 0.25 degrees {100f * w.Off / w.All:0.0}%; longest step {w.StepOld:0.0} mm, now {w.StepNew:0.0}"));
        }
        Console.WriteLine($"{order.Count} looked at, {worst.Values.Count(w => w.Mm <= 1 && w.Degrees <= .25f)} within 1 mm and 0.25 degrees all through");
        return 0;

        static (Vector3, Quaternion) Bone(BinaryReader r) => (new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
    }
}
