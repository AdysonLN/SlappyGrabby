using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace GrabbySlappy.Tests;

/// <summary>The counter and the move check themselves, on made-up source: what's planted is found.</summary>
internal static class Samples {
    private const string Game = "namespace FFXIVClientStructs { public struct GameObject { public int Index; } }";
    private const string Hands = """
        namespace GrabbySlappy;
        public sealed unsafe partial class Plugin {
            private const int Most = 4;
            private int holds;
            private static float reach = 1f;
            private int Kept { get; set; }
            private int Asked => holds;
            private event System.Action? Changed;
            private void Grab(nint who) { holds++; Changed?.Invoke(); ((FFXIVClientStructs.GameObject*)who)->Index = Kept; }
        }
        """;
    private const string Phone = """
        using System.Threading.Tasks;
        namespace GrabbySlappy;
        public sealed unsafe partial class Plugin {
            private void Call() { Task.Run(() => { }); Run(); reach = 2f; }
            private void Run() { int own = 1; var bytes = (byte*)&own; }
            private sealed class Window(Plugin plugin) { public int Holds => plugin.holds; }
        }
        """;

    private static Dictionary<string, int> Counts(params (string Path, string Text)[] files) => In([], files);
    private static Dictionary<string, int> In(string[] layers, params (string Path, string Text)[] files) => Counter.Count(Compiled(files), Layers.Read(layers)).ToDictionary(c => c.Name, c => c.Total);

    private static Seen Compiled(params (string Path, string Text)[] files) {
        var here = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        MetadataReference[] system = [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), MetadataReference.CreateFromFile(Path.Combine(here, "System.Runtime.dll"))];
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable);
        var game = CSharpCompilation.Create("FFXIVClientStructs", [CSharpSyntaxTree.ParseText(Game)], system, options);
        var trees = files.Select(f => (f.Path, Tree: CSharpSyntaxTree.ParseText(f.Text, path: f.Path))).ToList();
        var all = CSharpCompilation.Create("sample", trees.Select(t => t.Tree), [.. system, game.ToMetadataReference()], options);
        foreach(var wrong in all.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)) Program.Check("the sample compiles", false, wrong);
        return new(all, trees);
    }

    private static string Said(Dictionary<string, int> counts) => string.Join(" ", counts.Values);

    public static void Run() {
        Count();
        Owners();
        Layered();
        Kept();
        Made();
        LookedUp();
        Move();
    }

    private static void Made() {
        void Is(string what, string says, string body) {
            var saw = string.Join(" / ", Making.Against(Compiled(("Out.cs", "using System; class Out { object a, b = new(); int n; static object s = new(); object Of(object x) => x; Out() {\n" + body + "\n} }"))).Where(c => !c.Ok && c.Saw is string t && t.StartsWith("Out.cs")).Select(c => c.Saw));
            Program.Check(what, saw == says, saw);
        }
        Is("a field given a value twice in a constructor: said, and where", "Out.cs:3 a, first in line 2", "a = new();\nthis.a = new();");
        Is("...the second time within unsafe, or handed on at once", "Out.cs:3 a, first in line 2 / Out.cs:4 a, first in line 2", "a = new();\n{ a = new(); }\nOf(a = new());");
        Is("...another value only if, one made from what it had, one of another's", "", "n = 1;\nn += 2;\na = b;\nif(n > 0) a = new();\na = Of(a);\nvar o = new Out(); o.a = new();");
        Is("a field used before it has a value: said, and where", "Out.cs:2 a, given one in line 3", "Of(a);\na = new();");
        Is("...on the way to its own value", "Out.cs:2 a, given one in line 2", "a = Of(a);");
        Is("...asked later by a function, named only, one that has a value from the start", "", "Func<object> f = () => a; var name = nameof(a); Of(b);\na = new(); b = new();");
    }

    private static void LookedUp() {
        var source = Compiled(("Hands.cs", "class Holds(int handed) { int Handed => handed; internal int[] slots = []; internal void Grab() { } } sealed partial class Plugin { Holds holds = new(1); class Kind { } } class Settings { internal bool Loud; } class Far { internal int far; }"));
        string Wrong(string test, params string[] old) => string.Join(" / ", Named.Against(source, [("A/Program.cs", "string[] Homes => [\"Plugin\"];\n" + test)], old).Where(c => !c.Ok && c.What != "what the suites look up by name is there").Select(c => c.Saw));
        void Is(string what, string says, string test, params string[] old) => Program.Check(what, Wrong(test, old) == says, Wrong(test, old));
        Is("names there are: in a feature, a method, a type, a setting, one of two", "", "h.Get(\"holds.slots\"); h.Call(\"holds.Grab\", 1); Kind(\"Kind\"); h[\"Loud\"] = true; h.Get(\"slots|holds.slots\"); t.GetField(\"far\");");
        Is("one that has gone into a feature, one that's gone, one within a feature: said, and where", "A/Program.cs:2 slots / A/Program.cs:3 gone / A/Program.cs:4 holds.gone", "h.Get(\"slots\");\nField(t, \"gone\");\nh.Call(\"holds.gone\");");
        Is("...only a text, another library's type, what a primary constructor was handed", "", "Say(\"gone\"); a.GetType(\"Other.Thing\"); typeof(string).GetField(\"gone\"); h.Get($\"{x}\"); w[\"gone\"] = 1; h.Get(\"holds.handed\");");
        Is("...listed as an older build's: passes, listed and not needed: said", "more", "h.Get(\"gone\");", "# why", "gone", "more");
    }

    // (each rule: what breaks it, and beside it what looks alike and doesn't)
    private static void Owners() {
        void Is(string what, string number, int count, string text, params string[] layers) {
            var saw = In(layers, ("More.cs", "using System; namespace GrabbySlappy; public sealed partial class Plugin { internal int holds; private int Asked() => this.holds + holds; }\n" + text)).GetValueOrDefault(number);
            Program.Check($"{what}: {count}", saw == count, saw);
        }
        const string within = "uses of Plugin by the classes in it", open = "fields that aren't private", other = "fields used by another class", structs = "the game's structs in windows", handed = "functions handed to a constructor beyond three";
        Is("a window in Plugin that asks it, by \"plugin.\" and by \"?.\"", within, 2, "public sealed partial class Plugin { class Window(Plugin plugin) { int A => plugin.holds; int? B => plugin?.holds; } }");
        Is("...Plugin asking itself, and a class that's out", within, 0, "class Out(Plugin plugin) { int A => plugin.holds; }");
        Is("...that one is a use of old.", "uses of old.", 1, "class Out(Plugin plugin) { int A => plugin.holds; }");

        Is("a service of Dalamud's and the log aren't what's meant by a static of Plugin's", "static members of Plugin used outside it", 1, """
            class PluginServiceAttribute : Attribute { }
            public sealed partial class Plugin { [PluginService] internal static string Chat { get; set; } = ""; internal static int Log; internal static int Far() => 1; }
            class Out { int A => Plugin.Chat.Length + Plugin.Log + Plugin.Far(); }
            """);

        Is("fields and properties others can set", open, 4, "class Out { internal int A; public readonly int B; protected int C; internal int D { get; set; } }");
        Is("...private ones, consts, what's made once for all, what's only asked or set once", open, 0,
            "class Out { private int a; int b; internal const int C = 1; internal static readonly int D = 1; internal int E { get; private set; } internal int F => a + b; internal int G { get; init; } internal int H { get => a; set => a = value; } } struct Data { internal int A; }");
        Is("...in Plugin, in a class only its own can see", open, 0, "public sealed partial class Plugin { internal class In { internal int A; } } class Out { private class In { internal int A; } }");
        Is("...on the list of plain data", open, 1, "class Data { internal int A; internal class In { internal int B; } }", "plain data, for a test:", "  Data");

        Is("a field another class uses, twice: once", other, 1, "class Out { internal int A, B; int C => B; } class More { int Of(Out o) => o.A + o.A; }");
        Is("...Plugin using it", other, 1, "class Out { internal int A; } public sealed partial class Plugin { int Of(Out o) => o.A; }");
        Is("...a class in it using it, and what's only asked", other, 0, "class Out { internal int A; internal int B => A; class In { int Of(Out o) => o.A; } } class More { int Of(Out o) => o.B; }");

        Is("one kept for each thread, by its name", "ThreadStatic Out.one", 1, "class Out { [ThreadStatic] private static int one; }");
        Is("...one for all of them isn't", "ThreadStatic Out.one", 0, "class Out { private static int one; }");

        const string game = "{ unsafe int Of(nint who) { var one = (FFXIVClientStructs.GameObject*)who;\n return one->Index; } }";
        Is("the game's structs in a window, by lines", structs, 2, "class Window { } class Out : Window " + game);
        Is("...in a class of layer 5", structs, 2, "class Out " + game, "5 Edges:", "  Out");
        Is("...in a file of it that's still a part of Plugin", structs, 2, "public sealed unsafe partial class Plugin " + game, "5 Edges, not yet:", "  More.cs");
        Is("...in a feature, and a window without them", structs, 0, "class Window { } class Pane : Window { int Of() => 1; } class Out " + game, "4 Features:", "  Out");

        string Long(int lines) => $"class Out {{ void Of() {{{new string('\n', lines - 1)}}} }}";
        Is("a method of 301 lines", "methods over 300 lines", 1, Long(301));
        Is("...of 300", "methods over 300 lines", 0, Long(300));

        Is("five functions handed to a constructor, in both ways to write one", handed, 4, "class Out(Action a, Action b, Func<int> c, Action d, Func<int> e); class Old { Old(Action a, Action b, Func<int> c, Action d, Action<int> e) { } }");
        Is("...three, others beside them, and a method's five", handed, 0, "class Out(Action a, int x, Action b, Func<int> c, string y) { void Of(Action a, Action b, Action c, Action d, Action e) { } }");

        string[] limits = ["ThreadStatic Out.one: 1", "ThreadStatic Out.gone: 1"];
        var counts = new Dictionary<string, int> { ["ThreadStatic Out.one"] = 1, ["ThreadStatic Out.two"] = 1 };
        Program.Check("a new one by its name fails, one that's gone doesn't", string.Join(" ", Counter.Against(limits, counts).Where(c => !c.Ok).Select(c => c.What)) == "ThreadStatic Out.two");
        Program.Check("...lower takes that one off", Counter.Lowered(limits, counts).SequenceEqual(["ThreadStatic Out.one: 1"]));
    }

    private static void Layered() {
        const string source = """
            namespace GrabbySlappy;
            class Low { internal static int Of() => 1; }
            class Middle { int A => Low.Of(); }
            class One { internal static int Of() => 1; Two? two; int A => Low.Of(); }
            class Two { int A => One.Of(); }
            class Three { int A => One.Of(); }
            """;
        const string part = "namespace GrabbySlappy; public sealed partial class Plugin { internal static int Far() => 1; internal enum Kind { A } }";
        string[] list = ["# a comment", "1 Base:", "  Low", "3 Body:", "  Middle", "4 Features:", "  One Two", "  Three", "4 Features, not yet:", "  Hands.cs", "6 Plugin:", "  Plugin"];
        string Up(string more) => string.Join(" / ", Counter.Count(Compiled(("Hands.cs", part), ("More.cs", source + more)), Layers.Read([.. list, "3 Body:", "  New"])).Single(c => c.Name == Layers.Up).Places.Select(p => p.What));
        void Says(string what, string more, string says) => Program.Check(what, Up(more) == says, Up(more));
        Says("names of the same layer and of lower ones: nothing", "class New { Middle? m; int A => Low.Of(); }", "");
        Says("a type of a higher one, twice: once", "class New { One? a, b; One? c; }", "New (3) names One (4): One");
        Says("...a method, by the class's own name", "class New { int A => One.Of(); }", "New (3) names One (4): One, Of");
        Says("...an argument that's called like one", "class New { int A(int One) => One; }", "");
        Says("...a type that stands in Plugin: its file's layer", "class New { Plugin.Kind kind; }", "New (3) names Hands.cs (4): Kind");
        Says("...a static of Plugin's", "class New { int A => Plugin.Far(); }", "New (3) names Hands.cs (4): Far");
        Says("...Plugin itself", "class New { Plugin? old; }", "New (3) names Plugin (6): Plugin");
        Says("what's still in Plugin has nothing to keep yet", "class New { } public sealed partial class Plugin { Plugin? itself; }", "");

        var circles = Counter.Count(Compiled(("Hands.cs", part), ("More.cs", source)), Layers.Read(list)).Single(c => c.Name == Layers.Circles).Places;
        Program.Check("two features that name each other are a circle, one that only names isn't", circles.Count == 1 && circles[0].What.StartsWith("One (4) names Two (4)"), string.Join(" / ", circles.Select(c => c.What)));

        string Wrong(params string[] lines) => string.Join(" / ", Layers.Read(lines).Against(Compiled(("Hands.cs", part), ("More.cs", source))).Where(c => !c.Ok && c.What != "every class has its layer").Select(c => c.Saw));
        void Listed(string what, string says, params string[] lines) => Program.Check(what, Wrong(lines) == says, Wrong(lines));
        Listed("all of them listed: passes", "", list);
        Listed("a class without a layer: said", "Low (More.cs)", [.. list.Where(l => !l.Contains("Low"))]);
        Listed("a file of Plugin's without one: said", "Hands.cs", [.. list.Where(l => !l.Contains("Hands"))]);
        Listed("a class that's gone, a file that's no part of Plugin any more, plain data that's gone", "Gone / More.cs / Data", [.. list, "4 Features, not yet:", "  More.cs", "1 Base:", "  Gone", "plain data, saved:", "  Data"]);
        Listed("one listed twice, a class among the files, a layer there isn't", "Low / Stray / 7 Sky: / Stray", [.. list, "2 Scene:", "  Low", "4 Features, not yet:", "  Stray", "7 Sky:"]);
    }

    private static void Kept() {
        const string made = """
            using System;
            using System.Collections.Generic;
            namespace GrabbySlappy;
            internal static class ByAddress {
                internal static Dictionary<nint, T> Map<T>() => new();
                internal static HashSet<T> Set<T>(params Func<T, nint>[] about) => new();
            }
            internal sealed class Own<T> { }
            internal readonly record struct Hand(nint Who, int Side);
            """;
        const string kept = """
            using System.Collections.Generic;
            namespace GrabbySlappy;
            public sealed partial class Plugin {
                private readonly Dictionary<nint, int> made = ByAddress.Map<int>();
                private readonly HashSet<(nint Who, int Side)> madeSet = ByAddress.Set<(nint Who, int Side)>(k => k.Who);
                private readonly Dictionary<nint, int> plain = new(), second = new();
                private Dictionary<nint, int> swapped = ByAddress.Map<int>();
                private Dictionary<(int Side, nint Who), int>? late;
                private readonly HashSet<Hand> hands = new();
                private readonly Own<nint> own = new();
                private readonly Dictionary<nint, int>[] many = [];
                private static Dictionary<nint, int> Kept { get; } = new();
                private Dictionary<nint, int> Asked => made;
                private readonly Dictionary<string, nint> byName = new();
                private readonly List<nint> list = new();
                private nint one;
                private sealed class Inner { public readonly Dictionary<nint, int> There = new(); }
            }
            """;
        var fields = Keyed.All(Compiled(("ByAddress.cs", made), ("Kept.cs", kept)));
        var open = string.Join(" ", fields.Where(f => !f.Made).Select(f => f.Name.Split('.')[1]));
        Program.Check("what's kept by an address, and by nobody dropped: found", open == "plain second swapped late hands own many Kept There" && fields.Count(f => f.Made) == 2, open);
        string Wrong(params string[] lines) => string.Join(", ", Keyed.Against(lines, fields).Where(c => !c.Ok && c.What != "what's kept by an address").Select(c => c.Saw));
        string[] full = ["# a comment", "", "filled anew each frame:", "  Plugin.plain", "  Plugin.second", "  Plugin.swapped", "  Plugin.late", "  Plugin.hands", "", "by itself, after a while:", "  Plugin.own", "  Plugin.many", "  Plugin.Kept", "  Inner.There"];
        Program.Check("...all of it listed with a reason: passes", Keyed.Against(full, fields).All(c => c.Ok), Wrong(full));
        Program.Check("...one that isn't: said, and where", Wrong(full.Where(l => !l.Contains("late")).ToArray()) == "Kept.cs:8 Plugin.late", Wrong(full.Where(l => !l.Contains("late")).ToArray()));
        Program.Check("...one listed that isn't there any more, one that's dropped anyway, one twice", Wrong([.. full, "  Plugin.gone", "  Plugin.made", "  Plugin.own"]) == "Plugin.gone, Plugin.made, Plugin.own", Wrong([.. full, "  Plugin.gone", "  Plugin.made", "  Plugin.own"]));
        Program.Check("...under no reason: said", Wrong(["  Plugin.plain", .. full.Where(l => !l.Contains("plain"))]) == "Plugin.plain", Wrong(["  Plugin.plain", .. full.Where(l => !l.Contains("plain"))]));
    }

    private static void Count() {
        var counts = Counts(("Hands.cs", Hands), ("Phone.cs", Phone));
        // (4 fields: holds, reach, Kept, Changed; 2 of them named in Phone.cs. The window there asks Plugin once)
        Program.Check("the numbers of the sample", Said(counts) == "4 2 2 0 0 0 1 1 0 0 0 1 0 0 1 0 0 0 0 0 0 0", Said(counts));
        var limits = counts.Select(c => $"{c.Key}: {c.Value}").Prepend("# a comment: 3").ToList();
        Program.Check("at its limits it passes", Counter.Against(limits, counts).All(c => c.Ok));

        void Rises(string what, string name, params (string Path, string Text)[] files) {
            var over = Counter.Against(limits, Counts(files)).Where(c => !c.Ok).Select(c => c.What).ToList();
            Program.Check($"{what} fails", over.Contains(name), string.Join(", ", over));
        }
        (string, string) phone = ("Phone.cs", Phone);
        Rises("a planted field", "Plugin fields", ("Hands.cs", Hands.Replace("private int holds;", "private int holds; private bool planted;")), phone);
        Rises("a planted property that keeps something", "Plugin fields", ("Hands.cs", Hands.Replace("private int holds;", "private int holds; private bool Planted { get; set; }")), phone);
        Rises("a field another file now uses too", "Plugin fields used in other files", ("Hands.cs", Hands), ("Phone.cs", Phone.Replace("reach = 2f;", "reach = 2f; Kept = 1;")));
        Rises("another part of Plugin", "partial files", ("Hands.cs", Hands), phone, ("More.cs", "namespace GrabbySlappy; public sealed partial class Plugin { }"));
        Rises("another part in Forward", "partial files in Forward", ("Hands.cs", Hands), phone, ("Forward/More.cs", "namespace GrabbySlappy; public sealed partial class Plugin { }"));
        Rises("a hook made", "HookFromAddress", ("Hands.cs", Hands), phone, ("More.cs", "class Dalamud { public void HookFromAddress<T>(nint at) { } } class Hooks { void Make() => new Dalamud().HookFromAddress<int>(1); }"));
        Rises("a hook made by another than their owner", "HookFromAddress outside GameHooks.cs", ("Hands.cs", Hands), phone, ("More.cs", "class Dalamud { public void HookFromAddress<T>(nint at) { } } class Hooks { void Make() => new Dalamud().HookFromAddress<int>(1); }"));
        Rises("a task", "Task.Run", ("Hands.cs", Hands), phone, ("More.cs", "class More { void Work() => System.Threading.Tasks.Task.Run(() => { }); }"));
        Rises("a character made by another than their owner", "characters made or deleted outside OwnObjectsGame.cs", ("Hands.cs", Hands), phone, ("More.cs", "class Slots { public uint CreateBattleCharacter() => 0; } class More { void Make() => new Slots().CreateBattleCharacter(); }"));
        foreach(var call in new[] { "Create", "CleanupRender", "Dtor" })
            Rises($"a light's {call} called by another than its owner", "things in the world made or destroyed outside OwnObjectsGame.cs", ("Hands.cs", Hands), phone, ("More.cs", $"namespace Game.Graphics.Scene {{ class Light {{ public static void {call}() {{ }} }} }} class More {{ void Do() => Game.Graphics.Scene.Light.{call}(); }}"));
        Rises("a task begun by another than Background", "Task.Run outside Background.cs", ("Hands.cs", Hands), phone, ("More.cs", "class More { void Work() => System.Threading.Tasks.Task.Run(() => { }); }"));
        Rises("work that queues itself past Background", "work queued outside Background.cs", ("Hands.cs", Hands), phone, ("More.cs", "class More { void Work() => System.Threading.ThreadPool.UnsafeQueueUserWorkItem(_ => { }, null); }"));
        Rises("a cast of an address", "casts of an address", ("Hands.cs", Hands), phone, ("More.cs", "unsafe class More { int Of(nint who) => ((FFXIVClientStructs.GameObject*)(who + 8))->Index; }"));
        // (its fields are private: internal ones, so another class can ask for them)
        var open = Hands.Replace("private int holds", "internal int holds");
        Rises("asking the old Plugin", "uses of old.", ("Hands.cs", open), phone, ("More.cs", "namespace GrabbySlappy; class More(Plugin old) { int Of() => old.holds; }"));
        Rises("asking it under another name", "uses of old.", ("Hands.cs", open), phone, ("More.cs", "namespace GrabbySlappy; class More(Plugin plugin) { int Of() => plugin.holds; }"));

        var statics = Hands.Replace("private static float reach = 1f;", "internal static float reach = 1f; internal const int Best = 1; internal static int Far() => 2; internal enum Kind { One }");
        foreach(var (what, use) in new[] { ("field", "reach"), ("const", "Best"), ("method", "Far()"), ("field, by its class", "Plugin.reach") })
            Rises($"a static {what} of Plugin used by another class", "static members of Plugin used outside it", ("Hands.cs", statics), phone, ("More.cs", $"using static GrabbySlappy.Plugin; namespace GrabbySlappy; class More {{ float Of() => {use}; }}"));
        int Asked(string more) => Counts(("Hands.cs", statics), phone, ("More.cs", more))["static members of Plugin used outside it"];
        Program.Check("...twice is two", Asked("using static GrabbySlappy.Plugin; namespace GrabbySlappy; class More { float Of() => reach + reach; }") == 2);
        Program.Check("...a type that stands in it, one's own of the same name and what's asked in Plugin itself: not", Asked("""
            using static GrabbySlappy.Plugin;
            namespace GrabbySlappy;
            class More { Kind kind = Kind.One; int Of(int reach) => reach; }
            class Own { static int Far() => 1; int Of() => Far(); }
            public sealed partial class Plugin { class Inner { float Of() => reach + Best + Far(); } }
            """) == 0);

        Program.Check("a number without a limit fails", Counter.Against(limits.Skip(2), counts).Any(c => !c.Ok));
        Program.Check("a limit nothing counts fails", Counter.Against(limits.Append("Plugin feilds: 3"), counts).Any(c => !c.Ok));
        var lowered = Counter.Lowered(["# a comment: 3", "Plugin fields: 9", "Task.Run: 0"], counts);
        Program.Check("lower writes only what fell", lowered.SequenceEqual(["# a comment: 3", "Plugin fields: 4", "Task.Run: 0"]), string.Join(" / ", lowered));
    }

    private static Moved.Result Compare((string Path, string Text)[] before, params (string Path, string Text)[] after) => Moved.Compare(before.ToDictionary(f => f.Path, f => f.Text), after.ToDictionary(f => f.Path, f => f.Text));

    private static void Move() {
        const string step = """
                // (a pat, not a slap)
                private void Step(int by) {
                    if(by > 0) at += by * 2;
                    Tell("far  away");
                }
            """;
        const string rest = """
                private int at;
                private void Tell(string what) { }
                private static readonly float[] Turns = { 0.1f, 0.2f };
            """;
        string Part(params string[] members) => $"namespace GrabbySlappy;\npublic partial class Plugin {{\n{string.Join("\n", members)}\n}}\n";
        string Class(string name, params string[] members) => $"namespace GrabbySlappy;\ninternal sealed class {name}(Plugin old) {{\n{string.Join("\n", members)}\n}}\n";
        (string, string)[] before = [("source/Plugin.cs", Part(step, rest))];

        void Shows(string what, Moved.Result result, int shown, params string[] lines) =>
            Program.Check(what, result.Shown == shown && lines.All(l => result.Lines.Any(r => r.Contains(l))), string.Join(" / ", result.Lines));

        Shows("moved to another file, spaces changed: nothing shown", Compare(before, ("source/Plugin.cs", Part(rest)), ("source/Step.cs", Part(step.Replace("    ", "\t").Replace(") {", ")\n{")))), 0, "in another file");
        Shows("a planted line in a moved method", Compare(before, ("source/Plugin.cs", Part(rest)), ("source/Step.cs", Part(step.Replace("Tell(", "at--;\nTell(")))), 1, "changed  Plugin.Step", "    + at--;");
        Shows("a changed number in a moved table", Compare(before, ("source/Plugin.cs", Part(step)), ("source/Data.cs", Part(rest.Replace("0.2f", "0.3f")))), 1, "changed  Plugin.Turns", "+ private static readonly float[] Turns = { 0.1f, 0.3f };");
        Shows("spaces inside a text count", Compare(before, ("source/Plugin.cs", Part(step.Replace("far  away", "far away"), rest))), 1, "changed  Plugin.Step");
        Shows("a comment lost on the way", Compare(before, ("source/Plugin.cs", Part(step.Replace("// (a pat, not a slap)", ""), rest))), 1, "- // (a pat, not a slap)");
        Shows("a method lost on the way", Compare(before, ("source/Plugin.cs", Part(rest))), 1, "gone  Plugin.Step");
        Shows("a method added", Compare(before, ("source/Plugin.cs", Part(step, rest, "private void More() { }"))), 1, "new  Plugin.More");
        Shows("private made internal: named only", Compare(before, ("source/Plugin.cs", Part(step.Replace("private", "internal"), rest))), 0, "only the access keyword: 1  (Plugin.Step)");
        Shows("into a class that asks old.: named, its class is new", Compare(before, ("source/Plugin.cs", Part(rest)), ("source/Step.cs", Class("Steps", step.Replace("Tell(", "old.Tell(")))), 1, "new  Steps  ", "only \"old.\", or that and the access keyword: 1  (Steps.Step)");
        // (in Plugin itself "old" is only a variable's name, so there it's a change like any other)
        Shows("old. inside Plugin is shown", Compare(before, ("source/Plugin.cs", Part(step.Replace("Tell(", "old.Tell("), rest))), 1, "changed  Plugin.Step");
        (string, string)[] two = [("source/A.cs", Class("A", "void Draw() { One(); }")), ("source/B.cs", Class("B", "void Draw() { Two(); }"))];
        Shows("two methods of one name that changed places", Compare(two, ("source/A.cs", Class("A", "void Draw() { Two(); }")), ("source/B.cs", Class("B", "void Draw() { One(); }"))), 2, "changed places  A.Draw");
        Shows("one of two overloads changed", Compare([("source/A.cs", Class("A", "int Of(int a) => a;", "int Of(float a) => 1;"))], ("source/A.cs", Class("A", "int Of(float a) => 2;", "int Of(int a) => a;"))), 1, "- int Of(float a) => 1;", "+ int Of(float a) => 2;");
        const string look = "public sealed class Look { public int Kind; }";
        Shows("a type taken out of Plugin", Compare([("source/Plugin.cs", Part(rest, look))], ("source/Plugin.cs", Part(rest)), ("source/Look.cs", "namespace GrabbySlappy;\n" + look)), 1, "another full name  GrabbySlappy.Plugin.Look  ", "is now GrabbySlappy.Look  ");
        Shows("a type in another namespace, its access changed too", Compare([("source/Look.cs", "namespace GrabbySlappy;\n" + look)], ("source/Look.cs", "namespace GrabbySlappy.Data;\n" + look.Replace("public sealed", "internal sealed"))), 1, "is now GrabbySlappy.Data.Look  ");
        Shows("two that changed places, their access changed too", Compare(two, ("source/A.cs", Class("A", "internal void Draw() { Two(); }")), ("source/B.cs", Class("B", "internal void Draw() { One(); }"))), 2, "changed places  A.Draw");
        Shows("a class that got a base", Compare(two, ("source/A.cs", two[0].Item2.Replace("(Plugin old)", "(Plugin old) : Base")), two[1]), 1, "changed  A  ");
    }
}
