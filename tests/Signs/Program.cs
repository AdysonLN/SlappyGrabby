using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace GrabbySlappy.Tests;

// The signs' tables (source/SignTables.cs): each gesture there is has all it needs. And their words for pairs (source/SignText.cs), out and in again.
// The built GrabbySlappy.dll outside the game (tests/Contracts/Headless.cs): dotnet run, after a Debug build of source. No game.
// That the text is the one older versions send and read is held by tests/Contracts ("sign", "sign.point", "phone.sign1", "phone.sign5").
internal static class Program {
    private const int Retired = 13;
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }
    private static void None(string what, IEnumerable<string> wrong) { var all = wrong.ToList(); Check(what, all.Count == 0, string.Join(", ", all.Take(10))); }

    private static int Main() {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run();   // (Dalamud's types are there only from here on)
    }

    // ---- the plugin's

    private static Type Of(string type) => Headless.Dll.GetType("GrabbySlappy." + type, true)!;
    private static object? Ask(string on, string what, params object?[] args) {
        var method = Of(on).GetMethods(Headless.Any).Single(m => m.Name == what);
        return method.Invoke(null, args.Concat(method.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)).ToArray());
    }
    private static object Table(string name) => Headless.Field(Of("SignTables"), name)!.GetValue(null)!;
    private static object? Its(object of, string name) =>
        of.GetType().GetProperty(name, Headless.Any) is { } p ? p.GetValue(of) : Headless.Field(of.GetType(), name)!.GetValue(of);
    private static float Num(object of, string name) => (float)Its(of, name)!;
    private static object Kind(int number) => Enum.ToObject(Headless.Kind("Gesture")!, number);
    private static object Choice(int kind, bool animate = true, float height = 0) => Headless.New("SignChoice", ("Kind", kind), ("Animate", animate), ("Height", height));
    private static JsonElement Said(string words) => JsonDocument.Parse("{\"v\":1" + words + "}").RootElement;
    private static object?[] Both(object pair) => [((ITuple)pair)[0], ((ITuple)pair)[1]];

    private static int Run() {
        _ = Headless.Start();
        Tables();
        Places();
        Raised();
        Steps();
        Phones();
        Edits();
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Tables() {
        var names = (string[])Table("GestureNames");
        var numbers = Enum.GetValues(Headless.Kind("Gesture")!).Cast<object>().Select(Convert.ToInt32).ToArray();
        var chosen = numbers.Where(n => n > 0 && n < names.Length).ToArray();   // (the ones after them are only fingers on their way)
        Check("the names end with the last gesture that can be chosen", Kind(names.Length - 1).ToString() == "CheekHook", Kind(names.Length - 1));
        None("every gesture has a name, and 13 has none", Enumerable.Range(1, names.Length - 1).Where(n => (names[n].Length == 0) != (n == Retired)).Select(n => $"{n}"));
        Check("13 is no gesture", !numbers.Contains(Retired) && chosen.Length == names.Length - 2, chosen.Length);
        None("no two have the same name", names.Where(n => n.Length > 0).GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key));

        var wrong = new List<string>();
        foreach(var n in numbers.Where(n => n > 0)) for(var side = 0; side < 2; side++) {
            var shape = (float[])Ask("SignTables", "GestureShape", Kind(n), side)!;
            if(Crooked(shape) is { } why) wrong.Add($"{Kind(n)}:{side} {why}");
            if(Ask("SignTables", "AccentShape", Kind(n), side) is float[] accent && Crooked(accent) is { } also) wrong.Add($"{Kind(n)}:{side}, moved: {also}");
        }
        None("each has 84 numbers for either hand: 14 joints, each with a way and an across that stand on each other", wrong);
        None("the phone's camera has a shape for each of its signs", Enumerable.Range(1, 8).Where(n => !((IDictionary)Table("CameraSignShapes")).Contains(n)).Select(n => $"{n}"));

        List<string> nowhere = [], restless = [], stuck = [];
        foreach(var n in chosen) {
            object At(float time, bool animate = true, float height = 0) => Ask("SignTables", "GestureTarget", Choice(n, animate, height), time)!;
            var touches = (bool)Ask("SignTables", "SuggestiveSign", Kind(n))!;   // (these are measured from the lips and from each other, not from the shoulder)
            for(var time = 0f; time < 12; time += .1f) {
                var at = At(time);
                var offset = (Vector3)Its(at, "Offset")!;
                if(!float.IsFinite(offset.LengthSquared() + Num(at, "Tilt") + Num(at, "Turn") + Num(at, "Pitch") + Num(at, "Travel")) || !touches && offset == Vector3.Zero) { nowhere.Add($"{Kind(n)} at {time}"); break; }
            }
            if(!At(1, false).Equals(At(7.3f, false))) restless.Add($"{Kind(n)}");
            if(((Vector3)Its(At(0, false, 4), "Offset")!).Y <= ((Vector3)Its(At(0, false), "Offset")!).Y) stuck.Add($"{Kind(n)}");
        }
        None("each has a place for the hand, all the time it moves", nowhere);
        None("not animated it holds still", restless);
        None("each is raised by its height", stuck);

        var looks = (IDictionary)Its(Headless.Field(Of("IdleExpressions"), "IdleLooks")!.GetValue(null)!, "Value")!;
        None("the face that goes with one is there", chosen.Select(n => (Of: n, Look: (int)Ask("SignTables", "GestureLook", Kind(n))!)).Where(x => x.Look != 0 && !looks.Contains(x.Look)).Select(x => $"{Kind(x.Of)}: {x.Look}"));
    }

    /// <summary>What's wrong with a hand's shape.</summary>
    private static string? Crooked(float[] shape) {
        if(shape.Length != 84) return $"{shape.Length} numbers";
        for(var i = 0; i < 84; i += 6) {
            Vector3 way = new(shape[i], shape[i + 1], shape[i + 2]), across = new(shape[i + 3], shape[i + 4], shape[i + 5]);
            if(!(MathF.Abs(way.Length() - 1) < .001f && MathF.Abs(across.Length() - 1) < .001f && MathF.Abs(Vector3.Dot(way, across)) < .001f)) return $"joint {i / 6}: {way}, {across}";
        }
        return null;
    }

    private static void Places() {
        var keys = (string[])Table("SignKeys");
        var shapes = (IDictionary)Table("BuiltInSignShapes");
        Check("the phone's eight signs: a key, a label, a shape of 84 for each", keys.Length == 8 && ((string[])Table("SignLabels")).Length == 8 && shapes.Count == 8 && keys.All(k => shapes[k] is float[] { Length: 84 }));

        var names = (string[])Table("GestureNames");
        var wrong = new List<string>();
        foreach(DictionaryEntry one in (IDictionary)Table("SignEditDefaults")) {
            var parts = ((string)one.Key).Split(':');
            var (kind, side) = (int.Parse(parts[^2]), int.Parse(parts[^1]));
            if((string)Ask("SignTables", "SignEditKey", Kind(kind), side, parts[0] == "phone")! != (string)one.Key) wrong.Add($"{one.Key}: never asked for by this key");
            else if(kind >= names.Length || names[kind].Length == 0 || side is not (0 or 1)) wrong.Add($"{one.Key}: no such hand");
            else if(Ask("SignText", "SignEditRead", one.Value) is not { } edit) wrong.Add($"{one.Key}: can't be read");
            else if(((float[])Ask("SignText", "SignEditKept", edit)!).Zip((float[])one.Value!).Any(x => MathF.Abs(x.First - x.Second) > 2e-3f)) wrong.Add($"{one.Key}: read as another");
        }
        None("where a hand is put by default is for a gesture there is, and reads as it's written", wrong);
    }

    private static void Raised() {
        var names = (string[])Table("GestureNames");
        var wrong = new List<string>();
        foreach(var n in Enumerable.Range(1, names.Length - 1).Where(n => n != Retired)) {
            var words = (string)Ask("SignText", "CharacterSignState", Choice(n))!;
            if(Ask("SignText", "ReadCharacterSign", Said(words)) is not { } back || !Its(back, "Kind")!.Equals(Kind(n)) || (string)Ask("SignText", "CharacterSignState", back)! != words) wrong.Add(names[n]);
        }
        None("each gesture is said and understood", wrong);
        Check("no gesture: nothing said", (string)Ask("SignText", "CharacterSignState", Choice(0))! == "");
        var last = names.Length - 1;
        None("nothing is raised by a word that's no gesture", new[] { "[13,2,1,0,0,0,0]", $"[{last + 1},2,1,0,0,0,0]", "[0,2,1,0,0,0,0]", "[-1,2,1,0,0,0,0]", "[2,0,1,0,0,0,0]", "[2,4,1,0,0,0,0]", "[2,2,2,0,0,0,0]", "[2,2,1,0,0,0]",
            "[\"2\",2,1,0,0,0,0]", "[null,2,1,0,0,0,0]", "2", "null", "{}" }.Where(w => Ask("SignText", "ReadCharacterSign", Said(",\"hsg\":" + w)) != null));
        var far = Ask("SignText", "ReadCharacterSign", Said(",\"hsg\":[2,2,1,900,-900,1e39,\"x\"]"))!;
        Check("a gesture sent far off is kept within reach, and shows no face it wasn't sent with",
            (Num(far, "Height"), Num(far, "Width"), Num(far, "Reach"), Num(far, "Tilt")) == (45, -30, 0, 0) && Its(far, "Face") is false && Its(far, "Tongue") is false, far);

        var at = new Vector3(1.25f, -3.5f, 210.125f);
        Check("a point aimed at is said and understood", Ask("SignText", "ReadPoint", Said((string)Ask("SignText", "PointText", at)!)) is Vector3 seen && seen == at);
        Check("one that's nowhere isn't said", (string)Ask("SignText", "PointText", new Vector3(float.NaN, 0, 0))! == "");
        None("...nor understood", new[] { "[1,2]", "[1,2,\"3\"]", "[1,2,1e39]", "[1e6,0,0]", "7" }.Where(w => Ask("SignText", "ReadPoint", Said(",\"hspa\":" + w)) != null));
    }

    /// <summary>A sign's arm from frame to frame: up, down, down for another one, and both arms of a paired one.</summary>
    private static void Steps() {
        object Arm(int side, object choice) => Activator.CreateInstance(Of("SignArm"), side, choice)!;
        var step = Of("SignArm").GetMethod("Step", Headless.Any)!;
        // (the frames until it's there, never turning back on the way)
        (int Frames, bool Steady) Go(object arm, bool lowering, object? request) {
            var (frames, steady, was) = (0, true, Num(arm, "Weight"));
            while(frames < 200 && Num(arm, "Weight") != (lowering ? 0 : 1)) {
                step.Invoke(arm, [1 / 60f, lowering, request, true]);
                var now = Num(arm, "Weight");
                steady &= lowering ? now <= was + .02f : now >= was;
                (was, frames) = (now, frames + 1);
            }
            return (frames, steady);
        }
        var (wave, other) = (Choice(1), Choice(2));
        var arm = Arm(0, wave);
        var up = Go(arm, false, wave);
        Check("a sign comes up within a second and stays", up is { Frames: > 20 and < 60, Steady: true } && Its(arm, "Choice")!.Equals(wave), up);
        Check("its face comes with it, never ahead of the arm", Num(arm, "FaceWeight") is > 0 and <= 1);
        var down = Go(arm, true, null);
        Check("let go of, it goes down and its face with it", down is { Frames: > 20 and < 60, Steady: true } && Num(arm, "FaceWeight") == 0, down);
        arm = Arm(0, wave);
        Go(arm, false, wave);
        var quick = Go(arm, true, other);
        Check("down for another sign it's quicker, and still the old one until it's down", quick.Frames < down.Frames && quick.Steady && Its(arm, "Choice")!.Equals(wave), (quick, down));

        var paired = Enumerable.Range(1, ((string[])Table("GestureNames")).Length - 1).First(n => n != Retired && (bool)Ask("SignTables", "PairedSign", Kind(n))!);
        var both = Choice(paired);
        object left = Arm(0, both), right = Arm(1, both);
        var together = true;
        for(var frame = 0; frame < 90; frame++) {
            foreach(var one in new[] { left, right }) step.Invoke(one, [1 / 60f, frame >= 50, frame >= 50 ? null : both, true]);
            together &= Num(left, "Weight") == Num(right, "Weight") && Num(left, "Time") == Num(right, "Time");
        }
        Check("both arms of a two-handed sign come and go together", together && Num(left, "Weight") == 0, (Num(left, "Weight"), Num(right, "Weight")));
    }

    private static readonly string[] Held = ["Dist", "Side", "Up", "Turn", "Tilt", "Bulge", "UpperTwist", "ForeTwist"];

    private static void Phones() {
        List<string> wrong = [], plain = [];
        for(var sign = 1; sign <= 8; sign++) {
            var usual = Ask("SignTables", "SignDefault", sign)!;
            var words = (string)Ask("SignText", "PhoneSignState", sign, usual)!;
            // (the fifth was put elsewhere once: a pair from before has another place for it)
            if((words == $",\"sg\":[{sign}]") == (sign == 5)) plain.Add($"{sign}: {words}");
            var moved = Activator.CreateInstance(Of("SignPlace"))!;
            for(var i = 0; i < Held.Length; i++) Headless.Set(moved, Held[i], new[] { .125f, -.25f, .375f, -120.5f, 33.5f, .625f, 45.5f, -90 }[i]);
            foreach(var place in new[] { usual, moved }) {
                var back = Both(Ask("SignText", "ReadPhoneSign", Said((string)Ask("SignText", "PhoneSignState", sign, place)!))!);
                if((int)back[0]! != sign || Held.Any(h => MathF.Abs(Num(back[1]!, h) - Num(place, h)) > .051f)) wrong.Add($"{sign}");
            }
        }
        None("the phone's sign held as it comes: only which it is, but for the fifth", plain);
        None("each is understood, where it's held too", wrong);
        None("nothing is held up by a word that's no sign", new[] { "[]", "[0]", "[-3]", "[\"1\"]", "[null]", "1", "null", "{}" }.Where(w => Ask("SignText", "ReadPhoneSign", Said(",\"sg\":" + w)) != null));
        var far = Both(Ask("SignText", "ReadPhoneSign", Said(",\"sg\":[1,99,-99,1e39,\"x\",0,0]"))!)[1]!;
        Check("one sent far off is kept within reach, what's no number is as it comes", (Num(far, "Dist"), Num(far, "Side"), Num(far, "Up"), Num(far, "Turn")) == (1.5f, -1f, -.04f, -75f),
            string.Join(' ', Held.Select(h => Num(far, h))));
    }

    private static void Edits() {
        object Edit(Vector3 move, float swing) => Headless.New("SignEditData", ("Move", move), ("Turn", Quaternion.CreateFromAxisAngle(Vector3.UnitY, .5f)), ("Elbow", new Vector3(0, .25f, -.5f)), ("Swing", swing));
        object left = Edit(new(.125f, 0, -.25f), .5f), right = Edit(new(-.5f, .25f, 0), 0);
        object?[] Heard(string words) => Both(Ask("SignText", "ReadSignEdits", Said(words))!);
        static bool Same(object? said, object edit) => said is ITuple it && Vector3.Distance((Vector3)it[0]!, (Vector3)Its(edit, "Move")!) < 1e-3f &&
            MathF.Abs(Quaternion.Dot((Quaternion)it[1]!, (Quaternion)Its(edit, "Turn")!)) > .99999f && Vector3.Distance((Vector3)it[2]!, (Vector3)Its(edit, "Elbow")!) < 1e-3f;

        var none = (string)Ask("SignText", "SignEditText", null, null)!;
        Check("no hand moved: nothing said", none == "" && Heard(none) is [null, null]);
        var both = (string)Ask("SignText", "SignEditText", left, right)!;
        Check("both hands' edits are said and understood", Heard(both) is [{ } l, { } r] && Same(l, left) && Same(r, right), both);
        Check("one elbow's angle: both are said", both.EndsWith(",\"hsgw\":[0.5,0]"), both);
        var only = (string)Ask("SignText", "SignEditText", null, right)!;
        Check("the right one alone stays the right one", Heard(only) is [null, { } alone] && Same(alone, right) && !only.Contains("hsgw"), only);
        None("no hand is moved by what's no edit", new[] { "[[2,0,0,0,0,0,0,1]]", "[[0,0,0,0,0,0,0]]", "[[0,0,0,0,0,0,0,0]]", "[[0,1e39,0,0,0,0,0,1]]", "[[0,\"1\",0,0,0,0,0,1]]", "[0,0]", "3", "null" }.Where(w => Heard(",\"hsga\":" + w) is not [null, null]));
        Check("one hand that can't be read leaves the other", Heard(",\"hsga\":[[0,null,0,0,0,0,0,1],[1,0.5,0,0,0,0,0,1]]") is [null, ITuple { } kept] && (Vector3)kept[0]! == new Vector3(.5f, 0, 0));
        Check("one moved far off is kept within reach", Heard(",\"hsga\":[[0,50,0,0,0,0,0,1]]") is [ITuple { } far, null] && (Vector3)far[0]! == new Vector3(2, 0, 0));
        Check("an edit is kept as ten numbers, with an elbow's angle as eleven", ((float[])Ask("SignText", "SignEditKept", right)!).Length == 10 && ((float[])Ask("SignText", "SignEditKept", left)!).Length == 11);
        Check("one kept before there were elbows is still read", Ask("SignText", "SignEditRead", new float[] { .1f, 0, 0, 0, 0, 0, 1 }) != null);
    }
}
