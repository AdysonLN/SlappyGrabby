using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy.Tests;

// Crouching by hand (Crouch.cs): the wheel's notches, how far down each one is and who keeps that going into GPose and out again, who's crouched when
// in a frame, and what a crouch has moved. The built GrabbySlappy.dll outside the game; the legs themselves are a stand-in that writes down what it's asked.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static class Program {
    private static readonly IPlayerCharacter Me = Headless.Someone("Testa Probe", 0, default), Pal = Headless.Someone("Proba Secunda", 2, default),
        Copy = Headless.Someone("Testa Probe", 201, default), Mine = Headless.Someone("Acta Probe", 5, default), Posed = Headless.Someone("Proba Secunda", 202, default);
    private static int failed;

    private static Type Its => Headless.Dll.GetType("GrabbySlappy.Crouching", true)!;
    private static object? Of(object it, string field) => Headless.Field(it.GetType(), field)!.GetValue(it);
    private static T Static<T>(string method, params object[] args) => (T)Its.GetMethod(method, Headless.Any)!.Invoke(null, args)!;

    /// <summary>A crouching of its own, with whoever a case says is there.</summary>
    private sealed class Down {
        private readonly object it;
        internal nint You = Me.Address, Acting = Me.Address;
        internal bool GPosing;
        internal double Now = 100;
        internal readonly object Actor = Headless.New("ActorOne", ("Index", 5), ("Address", Mine.Address)), Pair = Headless.New("RemotePlayer", ("Uid", "TESTAPAL22"), ("Owner", Pal.Address));
        /// <summary>Whose legs were put how far down, in that order: "+" from the start, before the hands.</summary>
        internal readonly List<string> Legs = [];

        internal Down() {
            var people = Its.GetNestedType("People", Headless.Any)!;
            var made = people.GetConstructors(Headless.Any).Single(c => c.GetParameters().Length == 6);
            var of = made.GetParameters().Select(p => p.ParameterType).ToArray();
            var actors = Array.CreateInstance(of[3].GetGenericArguments()[0].GetElementType()!, 1);
            actors.SetValue(Actor, 0);
            var pairs = (IDictionary)Activator.CreateInstance(of[4])!;
            pairs["TESTAPAL22"] = Pair;
            var who = Expression.Parameter(typeof(nint));
            Func<nint, object?> pairOf = at => at == Pal.Address ? Pair : null;
            it = Its.GetConstructors(Headless.Any).Single(c => !c.IsStatic).Invoke([
                made.Invoke([(Func<nint>)(() => You), (Func<nint>)(() => Acting), (Func<bool>)(() => GPosing), Expression.Lambda(of[3], Expression.Constant(actors)).Compile(), pairs,
                    Expression.Lambda(of[5], Expression.Convert(Expression.Invoke(Expression.Constant(pairOf), who), of[5].GetGenericArguments()[1]), who).Compile()]),
                (Action<nint, float, bool>)((at, level, first) => Legs.Add(FormattableString.Invariant($"{Name(at)} {level:0.##}{(first ? "+" : "")}"))), (Func<double>)(() => Now)]);
        }

        internal object? Do(string method, params object?[] args) => Its.GetMethods(Headless.Any).Single(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(it, args);
        internal float Level(IPlayerCharacter who) => MathF.Round((float)Do("Level", who.Address)!, 3);
        internal float Yours => MathF.Round((float)Its.GetProperty("Yours", Headless.Any)!.GetValue(it)!, 3);
        internal float Panel { get => (float)Of(Actor, "Crouch")!; set => Headless.Set(Actor, "Crouch", value); }
        internal string All => string.Join(", ", ((IEnumerable)Do("All")!).Cast<(nint Actor, float Level)>().Select(o => FormattableString.Invariant($"{Name(o.Actor)} {o.Level:0.##}")).Order());

        /// <summary>A frame of the UI's: whose the wheel is.</summary>
        internal void Frame(IPlayerCharacter acting, bool copy = false) { Acting = acting.Address; Do("Whose", You, Acting, copy ? Copy.Address : (nint)0); }
        /// <summary>A bone update: these first, then everybody.</summary>
        internal string Bones(params IPlayerCharacter[] first) {
            Legs.Clear();
            Do("Begin");
            foreach(var who in first) Do("FirstIfDown", who.Address);
            Do("Apply");
            return string.Join(", ", Legs);
        }
    }

    private static string Name(nint at) => at == Me.Address ? "you" : at == Pal.Address ? "pair" : at == Copy.Address ? "copy" : at == Mine.Address ? "actor" : at == Posed.Address ? "posed" : at == 0 ? "nobody" : "?";

    private static Headless h = null!;
    private static void Case(string what, Action<Down, List<string>> look) {
        var wrong = new List<string>();
        Headless.Around(Me, Pal, Copy, Mine, Posed);
        try { look(new Down(), wrong); } catch(Exception ex) { wrong.Add((ex.InnerException ?? ex).ToString()); }
        Console.WriteLine($"{(wrong.Count == 0 ? "ok  " : "FAIL")} {what}{(wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong))}");
        if(wrong.Count > 0) failed++;
    }
    private static void Is(List<string> wrong, string what, object? now, object? wanted) { if(!Equals(now, wanted)) wrong.Add($"{what} is {now}, not {wanted}"); }

    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run();
    }

    /// <summary>(Only looked at once the libraries are found.)</summary>
    private static int Run() {
        Headless.Around(Me);
        h = Headless.Start();

        // ---- the wheel
        Case("a notch at a time from standing to right down: 40 of them, each one lower", (_, wrong) => {
            var (level, notches) = (0f, 0);
            for(; level < 2f && notches < 100; notches++) {
                var next = Static<float>("Wheel", level, .05f);
                if(next <= level) { wrong.Add($"stuck at {level}"); break; }
                level = next;
            }
            Is(wrong, "notches", notches, 40);
            Is(wrong, "one more", Static<float>("Wheel", level, .05f), 2f);
        });
        Case("back up from the heels: risen on the knees first, then the feet, then standing", (_, wrong) => {
            var level = 2f;
            var way = new List<string>();
            for(var i = 0; i < 100 && level > 0; i++) {
                level = Static<float>("Wheel", level, -.05f);
                var now = level > 2f ? "risen" : level > 1f + 1e-4f ? "on the knees" : level > 0 ? "squatting" : "standing";
                if(way.LastOrDefault() != now) way.Add(now);
            }
            Is(wrong, "the way", string.Join(", ", way), "on the knees, risen, squatting, standing");
        });
        Case("down to the deepest squat and up again: on the feet all the way", (_, wrong) => {
            var level = 0f;
            for(var i = 0; i < 20; i++) level = Static<float>("Wheel", level, .05f);
            Is(wrong, "20 notches down", MathF.Round(level, 4), 1f);
            for(var i = 0; i < 20; i++) if((level = Static<float>("Wheel", level, -.05f)) > 1f) { wrong.Add($"on the knees, {level}"); break; }
            Is(wrong, "20 up", level, 0f);
        });
        Case("risen on the knees and down again: sat back from there", (_, wrong) => {
            var level = Static<float>("Wheel", 1.05f, -.05f);
            Is(wrong, "risen", level > 2f, true);
            for(var i = 0; i < 3; i++) level = Static<float>("Wheel", level, -.05f);
            for(var i = 0; i < 4; i++) level = Static<float>("Wheel", level, .05f);
            Is(wrong, "on the knees", level is > 1f and < 1.1f, true);
        });
        Case("a kiss has the legs: the wheel goes on from as low as that, on its own notches", (d, wrong) => {
            d.Do("LegsAt", .52f);
            d.Do("Turn", -1f);
            Is(wrong, "level", d.Yours, .55f);
            d.Do("LegsAt", .9f);
            d.Do("Turn", -1f);
            Is(wrong, "down by hand already", d.Yours, .6f);
        });
        Case("...not from where a kiss had them some frames ago", (d, wrong) => {
            d.Do("LegsAt", .5f);
            var frame = (int)h.Get("renderFrame")!;
            h["renderFrame"] = frame + 3;
            d.Do("Turn", -1f);
            h["renderFrame"] = frame;
            Is(wrong, "level", d.Yours, .05f);
        });

        // ---- how far down each one is
        Case("you by the wheel, an actor by their panel, a pair as they send it", (d, wrong) => {
            d.Frame(Me);
            d.Do("Turn", -4f);
            d.Do("Set", Mine.Address, .7f);
            using var said = JsonDocument.Parse("{\"cr\":1.25}");
            Its.GetMethod("Receive", Headless.Any)!.Invoke(null, [d.Pair, said.RootElement]);
            Is(wrong, "levels", (d.Level(Me), d.Level(Mine), d.Level(Pal), d.Level(Posed)), (.2f, .7f, 1.25f, 0f));
            Is(wrong, "their panel", d.Panel, .7f);
            Is(wrong, "sent", d.Do("State"), ",\"cr\":0.2");
            d.Do("Stand");
            Is(wrong, "stood up", (d.Level(Me), d.Level(Mine), (string)d.Do("State")!), (0f, .7f, ""));
        });
        foreach(var (said, heard) in new[] { ("{}", 0f), ("{\"cr\":-3}", 0f), ("{\"cr\":99}", 2.26f), ("{\"cr\":\"1\"}", 0f), ("{\"cr\":1e99}", 0f) })
            Case($"a pair sends {said}", (d, wrong) => {
                Headless.Set(d.Pair, "Crouch", .5f);
                using var state = JsonDocument.Parse(said);
                Its.GetMethod("Receive", Headless.Any)!.Invoke(null, [d.Pair, state.RootElement]);
                Is(wrong, "level", MathF.Round((float)Of(d.Pair, "Crouch")!, 3), heard);
            });

        // ---- into GPose and out again
        Case("into GPose crouched: your copy is as far down, an actor as their panel had them", (d, wrong) => {
            GPose(d, .5f, .7f);
            Is(wrong, "levels", (d.Level(Copy), d.Level(Mine), d.Yours), (.5f, .7f, .5f));
            Is(wrong, "who's down", d.All, "actor 0.7, copy 0.5");
        });
        Case("another one picked in GPose: the wheel has theirs, your copy stays as it was", (d, wrong) => {
            GPose(d, .5f, .7f);
            d.Frame(Mine, true);
            Is(wrong, "the wheel", d.Yours, .7f);
            d.Do("Turn", -2f);
            Is(wrong, "levels", (d.Level(Copy), d.Level(Mine)), (.5f, .8f));
            Is(wrong, "who's down", d.All, "actor 0.8, copy 0.5");
            d.Frame(Posed, true);
            Is(wrong, "one who stands", d.Yours, 0f);
            d.Do("Turn", -1f);
            d.Frame(Copy, true);
            Is(wrong, "back to yours", (d.Yours, d.Level(Mine), d.Level(Posed)), (.5f, .8f, .05f));
        });
        Case("out of GPose with an actor picked: you as your copy was left, they as the wheel had them", (d, wrong) => {
            GPose(d, .5f, .7f);
            d.Do("Turn", -2f);
            d.Frame(Mine, true);
            d.Do("Turn", -2f);
            Out(d);
            Is(wrong, "levels", (d.Level(Me), d.Level(Mine), MathF.Round(d.Panel, 3)), (.6f, .8f, .8f));
            Is(wrong, "GPose's own", d.All, "you 0.6");
        });
        Case("out of GPose with your copy picked: the same", (d, wrong) => {
            GPose(d, .5f, .7f);
            d.Do("Turn", 2f);
            d.Do("Set", Mine.Address, 0f);
            Out(d);
            Is(wrong, "levels", (d.Level(Me), d.Level(Mine)), (.4f, 0f));
        });
        Case("somebody deleted in GPose: forgotten, whoever's at that address next stands", (d, wrong) => {
            GPose(d, .5f, 0);
            d.Do("Set", Posed.Address, 1.2f);
            Is(wrong, "put down", d.Level(Posed), 1.2f);
            Headless.Around(Me, Pal, Copy, Mine);
            d.Frame(Copy, true);
            Headless.Around(Me, Pal, Copy, Mine, Posed);
            Is(wrong, "level", d.Level(Posed), 0f);
        });
        Case("turned off in GPose: nobody's down, and nobody is once it's on again", (d, wrong) => {
            GPose(d, .5f, 0);
            d.Do("Set", Posed.Address, 1.2f);
            d.Do("Over");
            Is(wrong, "levels", (d.Level(Copy), d.Level(Posed), d.All), (0f, 0f, ""));
        });

        // ---- the bone update
        Case("everybody who's down is posed once, whoever's asked for early first", (d, wrong) => {
            Headless.Set(d.Pair, "Crouch", 1f);
            d.Panel = .7f;
            d.Do("Set", Me.Address, .5f);
            Is(wrong, "posed", d.Bones(), "you 0.5, pair 1, actor 0.7");
            Is(wrong, "the pair early, asked for twice", d.Bones(Pal, Pal, Posed), "pair 1+, you 0.5, actor 0.7");
            Is(wrong, "early", ((bool)d.Do("PosedEarly", Pal.Address)!, (bool)d.Do("PosedEarly", Me.Address)!), (true, false));
        });
        Case("in GPose: the one picked by the wheel, the others by what they kept, nobody twice", (d, wrong) => {
            GPose(d, .5f, .7f);
            d.Do("Set", Posed.Address, 1.2f);
            Is(wrong, "posed", string.Join(", ", d.Bones().Split(", ").Order()), "actor 0.7, copy 0.5, posed 1.2");
        });
        Case("up again: still posed for two seconds, on the way to standing, then left alone", (d, wrong) => {
            d.Do("Set", Me.Address, .5f);
            d.Bones();
            d.Do("Stand");
            d.Now += 1.9;
            Is(wrong, "after 1.9 s", (d.Bones(), (bool)d.Do("SeenDown", Me.Address)!), ("you 0", true));
            d.Now += .2;
            Is(wrong, "after 2.1 s", (d.Bones(), (bool)d.Do("SeenDown", Me.Address)!), ("", false));
        });
        Case("their legs taken over by a lean: not seen up from the crouch", (d, wrong) => {
            d.Do("Set", Me.Address, .5f);
            d.Bones();
            d.Do("Stand");
            d.Do("Forget", Me.Address);
            Is(wrong, "posed", d.Bones(Me), "");
        });
        Case("a mouth's DPS crouches them in the middle of it: not again after", (d, wrong) => {
            d.Do("Set", Me.Address, .5f);
            d.Legs.Clear();
            d.Do("Begin");
            d.Do("DownOnce", Me.Address);
            d.Do("DownOnce", Me.Address);
            d.Do("Apply");
            Is(wrong, "posed", string.Join(", ", d.Legs), "you 0.5");
        });

        // ---- what it moved
        Case("which bones a crouch moved is known for this frame alone", (d, wrong) => {
            d.Do("NotePosed", Me.Address, new HashSet<int> { 3, 4 }, false);
            d.Do("NotePosed", Me.Address, new HashSet<int> { 9 }, true);
            string Bones() => d.Do("PosedNow", Me.Address) is HashSet<int> bones ? string.Join(" ", bones.Order()) : "not";
            Is(wrong, "one on top of the other", Bones(), "3 4 9");
            d.Do("NotePosed", Me.Address, null, false);
            Is(wrong, "put back only", Bones(), "");
            var frame = (int)h.Get("renderFrame")!;
            h["renderFrame"] = frame + 1;
            Is(wrong, "the next frame", Bones(), "not");
            h["renderFrame"] = frame;
        });
        Case("a point of the hips goes where the crouch put them, and turns with them", (d, wrong) => {
            var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
            hkQsTransformf[] before = [At(new(0, 1.5f, 0), default), At(new(0, 1.2f, 0), default), At(new(0, 1, 0), default)], after = [At(new(0, 1, 0), default), At(new(0, .7f, 0), default), At(new(0, .5f, 0), quarter)];
            Its.GetMethod("Shifted", Headless.Any)!.CreateDelegate<Shifting>(Headless.Field(typeof(Down), "it")!.GetValue(d)!)(Me.Address, before, after);
            object?[] ask = [Me.Address, new Vector3(0, 1, .1f), 2, null];
            var moved = (Vector3)Its.GetMethods(Headless.Any).Single(m => m.Name == "Moved" && m.GetParameters().Length == 4).Invoke(Headless.Field(typeof(Down), "it")!.GetValue(d), ask)!;
            if((moved - new Vector3(.1f, .5f, 0)).Length() > 1e-5f) wrong.Add($"at {moved}");
            if(MathF.Abs(Quaternion.Dot((Quaternion)ask[3]!, quarter)) < .9999f) wrong.Add($"turned {ask[3]}");
            var bone = Matrix4x4.CreateTranslation(0, 1, .1f) * (Matrix4x4)d.Do("Hung", Me.Address, "n_sippo_a")!;
            if((bone.Translation - moved).Length() > 1e-5f) wrong.Add($"a tail's bone at {bone.Translation}");
            var frame = (int)h.Get("renderFrame")!;
            h["renderFrame"] = frame + 4;
            Is(wrong, "still four frames on", d.Do("Shifts", Me.Address), false);
            h["renderFrame"] = frame;
            d.Do("NotShifted", Me.Address);
            Is(wrong, "standing", d.Do("Shifts", Me.Address), false);
        });

        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private delegate void Shifting(nint who, ReadOnlySpan<hkQsTransformf> before, ReadOnlySpan<hkQsTransformf> after);

    private static hkQsTransformf At(Vector3 at, Quaternion turn) {
        if(turn == default) turn = Quaternion.Identity;
        var bone = new hkQsTransformf();
        (bone.Translation.X, bone.Translation.Y, bone.Translation.Z) = (at.X, at.Y, at.Z);
        (bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
        (bone.Scale.X, bone.Scale.Y, bone.Scale.Z) = (1, 1, 1);
        return bone;
    }

    /// <summary>You and an actor of yours this far down, then GPose: a frame as yourself still, then as your copy there.</summary>
    private static void GPose(Down d, float you, float actor) {
        d.Frame(Me);
        d.Do("Set", Me.Address, you);
        d.Panel = actor;
        d.GPosing = true;
        d.Frame(Me);
        d.Frame(Copy, true);
    }
    private static void Out(Down d) {
        d.GPosing = false;
        d.Frame(Me);
    }
}
