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
        Cut();
        Mapping();
        Paged();
        Solved();
        Lists();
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

        Is("only the service marked by Dalamud is left out of the count", "static members of Plugin used outside it", 2, """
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

        Program.Check("...and says what to do instead, and where that's written", Counter.Against(counts.Select(c => $"{c.Key}: -1"), counts).All(c => !c.Ok && c.Saw.Contains("(docs/") && c.Saw.Length > 80));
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

    private static void Paged() {
        var files = Parsed(("Lamp.cs", "class Lamp(int cord) { int oil; void Light() { } enum Colour { Red } } enum Shade { Paper } class Torch : Lamp { }"));
        void Is(string what, string says, string page) {
            var saw = string.Join(" / ", Pages.Against([("docs/page.md", page)], ["Lamp", "Light", "Colour", "Red", "Shade", "Paper", "Torch", "Match", "Lamp.cs"], Pages.Members(files.Select(f => f.Tree)),
                path => path == "docs/other.md" ? "# Other\n## How it's lit, and why\n" : null).Where(s => !s.Ok && s.What[0] != 'w').Select(s => $"{s.Saw}"));
            Program.Check(what, saw == says, saw);
        }
        Is("a page that names what's there: nothing said", "", "`Lamp`, `Lamp.Light(...)`, `Lamp.Colour`, `Shade.Paper`, `Lamp.cs`, `a word`, `lamp`");
        Is("...a class that's gone", "docs/page.md:2 Candle", "`Lamp`\n`Candle`");
        Is("...a member another class has", "docs/page.md:1 Lamp.Match (Lamp has no Match)", "`Lamp.Match`");
        Is("...one with a base may have more", "", "`Torch.Match`");
        Is("...a file that's gone, an example left alone", "docs/page.md:1 Candle.cs", "`Candle.cs`\n```\n`Wick.cs`\n```");
        Is("...links: there, to a heading, to one that's gone, nowhere", "docs/page.md:3 other.md#lit / docs/page.md:4 gone.md", "[a](other.md) [b](https://x.y/z)\n[c](other.md#how-its-lit-and-why)\n[d](other.md#lit)\n[e](gone.md)");
    }

    private static void Mapping() {
        void Is(string what, string? says, string above) { var saw = Map.Said(above.ReplaceLineEndings("\n") + "\n"); Program.Check(what, saw == says, saw ?? "nothing"); }
        Is("what a class is for: the first sentence, its marks taken off", "Who holds Hand.Left (e.g. a pair. Or you) and a, b < c.", "/// <summary>Who holds <see cref=\"Hand.Left\"/> (e.g. a pair. Or you)\n/// and <c>a, b &lt; c</c>. Not the feet.</summary>\n/// <param name=\"x\">One.</param>");
        Is("...from a comment right above", "A lamp, hung up.", "// Something else.\n\n// A lamp,\n// hung up. It swings.");
        Is("...none: one further up, a remark in brackets", null, "// A lamp.\n");
        Is("...none: a remark in brackets", null, "// (one at a time)");
        Is("...a long one, cut where it takes a breath", new string('a', 100) + " ...", $"/// <summary>{new string('a', 100)}, {new string('b', 70)} {new string('c', 70)}.</summary>");

        var files = Parsed(("RpLamp.cs", "/// <summary>A lamp | a light.</summary>\nclass Lamp { class Wire { } }\nclass Bulb { }"), ("PropCup.cs", "// A cup.\nclass Cup { }"), ("PropCan.cs", "// A can.\nclass Can { }"), ("Zoom.cs", "partial class Zoom { }"), ("Aim.cs", "// How it aims.\npartial class Zoom { }"));
        var layers = Layers.Read(["1 Base:", "  Zoom", "4 Features:", "  Lamp Bulb Cup Can", "4 Features, not yet:", "  Old.cs"]);
        var classes = Map.Classes(files);
        var written = Map.Written(layers, classes);
        var rows = string.Join(" / ", written.Where(l => l is ['#', '#', ..] or ['|', ' ', '`', ..]));
        Program.Check("the map: by layer, by file, by the alphabet, what's within another left out", rows == @"## 1 Base / | `Zoom` | `Zoom.cs` and others |  | / ## 4 Features / ### Props / | `Bulb` | `RpLamp.cs` |  | / | `Can` | `PropCan.cs` | A can. | / | `Cup` | `PropCup.cs` | A cup. | / | `Lamp` | `RpLamp.cs` | A lamp \| a light. |", rows);
        Program.Check("...the same with the files the other way round", Map.Written(layers, Map.Classes([.. Enumerable.Reverse(files)])).SequenceEqual(written));
        Program.Check("...up to date, not any more, not there", Map.Against(written, written).Ok && !Map.Against([.. written.SkipLast(1)], written).Ok && !Map.Against([], written).Ok);
        var unsaid = Map.Unsaid(files).ToList();
        Program.Check("those that don't say what they're for", string.Join(" ", unsaid.Select(u => u.Name)) == "Bulb Zoom", string.Join(" ", unsaid.Select(u => u.Name)));
        Program.Check("...an old one passes, a new one doesn't", Shape.Against([$"{Shape.Unsaid}, for a test:", "  Zoom"], unsaid).Where(c => !c.Ok && $"{c.Saw}".StartsWith("Bulb")).Count() == 1 && !Shape.Against([$"{Shape.Unsaid}, for a test:", "  Zoom"], unsaid).Any(c => $"{c.Saw}".StartsWith("Zoom")));
    }

    private static List<(string Path, SyntaxTree Tree)> Parsed(params (string Path, string Text)[] files) => files.Select(f => (f.Path, CSharpSyntaxTree.ParseText(f.Text, path: f.Path))).ToList();

    private static void Cut() {
        string Class(string name, int lines, string within = "") => $"class {name} {{ {within}{new string('\n', lines - 1)}}}\n";
        string Fields(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"int f{i}; "));
        string Methods(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"void M{i}() {{ }} "));
        List<Shaped> Found(params (string, string)[] files) => Shape.All(Parsed(files), new HashSet<string> { "Data" });
        void Is(string what, string says, params (string, string)[] files) {
            var saw = string.Join(" / ", Found(files).Select(f => $"{f.Rule}: {f.Name} {f.Count}"));
            Program.Check(what, saw == says, saw);
        }
        Is("a file named after its class, after the class it has a part of, with small ones beside it, a part of Plugin", "", ("Hand.cs", Class("Hand", 61) + Class("Finger", 60) + "enum Side { Left } record Spot(int X);"), ("ArmWay.cs", Class("Arm", 5)), ("Leg.cs", Class("Legs", 5)), ("Frame.cs", Class("Plugin", 5)));
        Is("...after none of them: said", "files named after no class in them: Grip.cs 1", ("Grip.cs", Class("Hand", 5) + Class("Arm", 5)));
        Is("two classes over 60 lines in one file", "files with several classes of their own: Hand.cs 2", ("Hand.cs", Class("Hand", 61) + Class("Arm", 61)));
        Is("...one of them within the other", "", ("Hand.cs", Class("Hand", 200, Class("Arm", 80))));
        Is("a file of 501 lines, one of 500", "files that are too long: Hand.cs 501", ("Hand.cs", Class("Hand", 500)), ("Arm.cs", Class("Arm", 499)));
        Is("a class in two files, one in two parts of one file, Plugin in two", "classes in several files: Hand 2", ("Hand.cs", "partial class Hand { }"), ("HandAim.cs", "partial class Hand { }"), ("Arm.cs", "partial class Arm { } partial class Arm { }"), ("Plugin.cs", "partial class Plugin { }"), ("PluginMore.cs", "partial class Plugin { }"));
        Is("31 fields, what keeps something and what it's handed among them", "classes with many fields: Hand 31", ("Hand.cs", $"class Hand(int handed) {{ {Fields(29)} int Kept {{ get; set; }} int Asked => f0; const int One = 1; static readonly int Two = 2; }}"));
        Is("...30 of them, and plain data", "", ("Hand.cs", $"class Hand {{ {Fields(30)} }}"), ("Data.cs", $"class Data {{ {Fields(50)} }}"));
        Is("41 methods in two parts, 40", "classes in several files: Hand 2 / classes with many methods: Hand 41", ("Hand.cs", $"partial class Hand {{ {Methods(40)} }}"), ("HandMore.cs", "partial class Hand { void More() { } }"), ("Arm.cs", $"class Arm {{ {Methods(40)} }}"));

        var old = Found(("Grip.cs", Class("Hand", 720)));
        string[] list = ["# a comment", "files named after no class in them, for a test:", "  Grip.cs", "files that are too long, for a test:", "  Grip.cs 800", "  Gone.cs 900  # why"];
        string Wrong(IReadOnlyList<Shaped> found, params string[] lines) => string.Join(" / ", Shape.Against(lines, found).Where(c => !c.Ok && c.What != "how files and classes are cut").Select(c => $"{c.What.Split('.')[0]}: {$"{c.Saw}".Split(' ', ',')[0]}"));
        Program.Check("old ones listed: pass, and what's gone is only told", Wrong(old, list) == "" && Shape.Against(list, old).Any(c => c.Ok && $"{c.Saw}".StartsWith("1 of its lines")), Wrong(old, list));
        Program.Check("...one that isn't, one that grew: said", Wrong(old, [.. list.Where(l => l != "  Grip.cs").Select(l => l.Replace("800", "700"))]) == "files named after no class in them, a new one: Grip.cs / files that are too long, an old one that grew: Grip.cs", Wrong(old, [.. list.Where(l => l != "  Grip.cs").Select(l => l.Replace("800", "700"))]));
        Program.Check("...the message says what to do instead, and where that's written", Shape.Against([], old).Where(c => !c.Ok && c.Saw is not null).Take(2).All(c => c.What.Contains("class") && c.What.Contains("testing.md, section")));
        Program.Check("...no such rule, under no rule, not a line, twice", Wrong([], "  Early.cs", "files too wide, for a test:", "  Grip.cs 5 5", "files that are too long, for a test:", "  Grip.cs 800", "  Grip.cs 900") .Split(" / ").Length == 3, Wrong([], "  Early.cs", "files too wide, for a test:", "  Grip.cs 5 5", "files that are too long, for a test:", "  Grip.cs 800", "  Grip.cs 900"));
        var lowered = Shape.Lowered([.. list.Select(l => l.Replace("800", "1200  # it's tables"))], old);
        Program.Check("lower takes down what fell, takes off what's gone, and keeps why", lowered.SequenceEqual([.. list.Take(4), "  Grip.cs 800  # it's tables"]), string.Join(" / ", lowered));
    }

    // (each sign: what gives a solver away, and beside it what looks alike and isn't one)
    private static void Solved() {
        void Is(string what, string says, string method) {
            var saw = string.Join(" / ", Solvers.All(Parsed(("Out.cs", $"class Out {{ {method} }}"))).Select(s => $"{s.Name}: {s.Signs}"));
            Program.Check(what, saw == says, saw);
        }
        Is("a joint's angle from three lengths", "Out.Bend: lengths", "float Bend(float a, float b, float c) => MathF.Acos(Math.Clamp((a * a + b * b - c * c) / (2 * a * b), -1, 1));");
        Is("...squared in other ways, the angle left out", "Out.Along: lengths", "float Along(Vector3 to, float b, float c) { var far = to.Length(); return (to.LengthSquared() - (b * b - MathF.Pow(c, 2))) / (2 * far); }");
        Is("...two squares, three added up, three not divided", "", "float Of(float a, float b, float c) => (a * a - b * b) / c + (a * a + b * b + c * c) / 3 + a * a + b * b - c * c;");
        Is("a bone turned from one way to another", "Out.Aim: bone", "void Aim() { RotateSubtree(body, pose, index, at, FromTo(next - at, goal - at)); }");
        Is("...by a turn it was handed, and a thing that isn't a bone", "", "void Put(Quaternion by) { RotateSubtree(body, pose, index, at, by); } void Lay() { glass.Turn = FromTo(up, way); }");
        Is("a head turned toward something", "Out.Look: toward", "Quaternion Look(Vector3 head, Vector3 to) => Quaternion.CreateFromAxisAngle(Vector3.Cross(head, to), MathF.Min(MathF.Acos(Vector3.Dot(head, to)), 1));");
        Is("...only how far off it is, and a glass tipped the same way", "", "float Off(Vector3 head, Vector3 to) => MathF.Acos(Vector3.Dot(head, to)); Quaternion Tip(Vector3 up, Vector3 to) => Quaternion.CreateFromAxisAngle(Vector3.Cross(up, to), MathF.Acos(Vector3.Dot(up, to)));");
        Is("the easiest of many ways for an elbow, by an if, past a continue, two at once", "Out.A: tries / Out.B: tries / Out.C: tries", """
            float A() { float best = 9; for(int i = 0; i < 9; i++) { var elbow = Quaternion.CreateFromAxisAngle(way, i); var c = Of(elbow); if(c < best) best = c; } return best; }
            float B() { float least = 9; for(int i = 0; i < 9; i++) { var cost = Of(elbow, i); if(!(cost < least)) continue; least = cost; } return least; }
            float C() { float least = 9; int at = 0; foreach(var arm in arms) { var cost = Of(arm); if(cost < least) (least, at) = (cost, 1); } return least; }
            """);
        Is("...the nearest hand to a spot", "", "int Near() { float best = 9; int at = 0; for(int i = 0; i < 9; i++) { var far = Vector3.Distance(hands[i], spot); if(far < best) { best = far; at = i; } } return at; }");
        Is("a back bent on and on till it's there", "Out.Lean: closer", "void Lean() { for(int i = 0; i < 9; i++) { spine = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(side, .1f) * spine); if((Lips(spine) - goal).Length() < .01f) break; } }");
        Is("...turned once each time, by how long it's been", "", "void Spin() { hand = Quaternion.CreateFromAxisAngle(side, dt) * hand; }");
        Is("a knee's angle between two bounds, halved, and steps halved", "Out.Knee: halving / Out.Hip: halving", "float Knee() { float lo = 0, hi = 3; for(int i = 0; i < 9; i++) { var d = (lo + hi) / 2; if(Of(d) < far) lo = d; else hi = d; } return lo; } float Hip() { float step = 1; while(step > .01f) { if(!Try(step)) step *= .5f; } return step; }");
        Is("...the same for a glass's level", "", "float Level() { float lo = 0, hi = 3; for(int i = 0; i < 9; i++) { var d = (lo + hi) / 2; if(Of(d) < full) lo = d; else hi = d; } return lo; }");

        var found = Solvers.All(Parsed(("Out.cs", "class Out { float Knee(float a, float b, float c) => (a * a + b * b - c * c) / a; class In { float Hip(float a, float b, float c) => (a * a + b * b - c * c) / a; } }")));
        string Wrong(params string[] lines) => string.Join(" / ", Solvers.Against(lines, found).Where(c => !c.Ok && c.What != "solvers in the plugin").Select(c => c.Saw));
        Program.Check("a solver that isn't listed: said, and where, and whom to ask", Wrong("still to go to APE, for a test:", "  Out.Knee") == "Out.cs:1 Out.In.Hip (by its lengths)" && Solvers.Against([], found).Count(c => !c.Ok && c.What.Contains("ArmPlacer") && c.What.Contains("BodyReach") && c.What.Contains("HeadSolver")) == 2, Wrong("still to go to APE, for a test:", "  Out.Knee"));
        string[] list = ["still to go to APE, for a test:", "  Out.Knee", "  Out.Gone", "not a body's, for a test:", "  Out.In.Hip  # it's a pump's"];
        Program.Check("...both listed, one that's gone only told; lower takes that one off", Wrong(list) == "" && Solvers.Lowered(list, found).SequenceEqual(list.Where(l => l != "  Out.Gone")), string.Join(" / ", Solvers.Lowered(list, found)));
    }

    private static void Lists() {
        const string structure = "tests/Structure/", promised = "tests/Contracts/";
        void Is(string what, string says, Changed file, string messages = "") {
            var saw = string.Join(" / ", Since.Against([file], messages).Where(c => !c.Ok && c.What != "the lists and what's promised others").Select(c => c.Saw));
            Program.Check(what, saw == says, saw);
        }
        string[] limits = ["# a comment: 3", "Plugin fields: 4", "ThreadStatic Out.one: 1", "Task.Run: 1"];
        Changed Limits(params string[] now) => new(structure + "limits.txt", limits, now);
        Is("a limit lowered, one kept for each thread gone: pass", "", Limits("Plugin fields: 3", "Task.Run: 1"));
        Is("a limit raised, a new one, one taken off: said", "Plugin fields / ThreadStatic Out.two / Task.Run", Limits("Plugin fields: 5", "ThreadStatic Out.one: 1", "ThreadStatic Out.two: 1"));
        Is("...raised, and a commit says why", "", Limits("Plugin fields: 5", "ThreadStatic Out.one: 1", "Task.Run: 1"), "A message\n\nRaises: Plugin fields, because the lamp is one of the game's own\nMore of it");
        Is("...it says it of another, says no why, only talks of it", "Plugin fields", Limits("Plugin fields: 5", "ThreadStatic Out.one: 1", "Task.Run: 1"), "Raises: Task.Run, because it has to be so\nRaises: Plugin fields\nRaises: Plugin fields, because so\nIt raises Plugin fields, because it has to");
        Is("a list that's new, a list that's gone", "tests/Structure/shape.txt", new(structure + "shape.txt", ["files that are too long:", "  A.cs 600"], null));
        Is("...new", "", new(structure + "shape.txt", null, ["files that are too long:", "  A.cs 600"]));
        Is("...a rule that's new, with the old ones it found; one of no rule", "D.cs", new(structure + "shape.txt", ["files that are too long:", "  A.cs 600"], ["files that are too long:", "  A.cs 600", $"{Shape.Unsaid}, from before the rule:", "  Lamp", "  Cup", "files that are fine:", "  D.cs"]));
        Is("a file that may be longer, one that's new in the list, one that may be shorter", "A.cs / C.cs", new(structure + "shape.txt", ["files that are too long, some:", "  A.cs 600", "  B.cs 600"], ["files that are too long, said otherwise:", "  A.cs 700", "  B.cs 500", "  C.cs 600  # tables"]));
        string[] solvers = ["still to go to APE, arms:", "  Out.Knee", "not a body's:", "  Out.Pump"];
        Is("a new solver still to go, one without why, one with it, one that's gone", "Out.Hip / Out.Hose", new(structure + "solvers.txt", solvers, ["still to go to APE, arms:", "  Out.Hip  # later perhaps", "not a body's:", "  Out.Pump", "  Out.Hose", "  Out.Rope  # a rope has no joints"]));
        Is("...one that was let be and now is to go", "Out.Pump", new(structure + "solvers.txt", solvers, ["still to go to APE, arms:", "  Out.Knee", "  Out.Pump"]));
        Is("a new part of Plugin, a new class, one that's come out", "New.cs", new(structure + "layers.txt", ["4 Features, not yet:", "  Old.cs Moved.cs"], ["4 Features:", "  Old Fresh", "4 Features, not yet:", "  New.cs", "6 Plugin, not yet:", "  Moved.cs"]));
        Is("a field kept by an address that's new: told, not failed", "", new(structure + "byaddress.txt", ["filled anew:", "  A.b"], ["filled anew:", "  A.b", "  A.c"]));
        const string old = promised + "reference/1163ef5/types.txt", differences = promised + "reference/differences.txt";
        Is("a line of a reference changed, one more, the file gone", $"{old}", new(old, ["a", "b"], ["a", "c"]));
        Is("...one more", old, new(old, ["a", "b"], ["a", "b", "b"]));
        Is("...gone", old, new(old, ["a", "b"], null));
        Is("a new reference, a difference explained", "", new(old, null, ["a"]));
        Is("...explained", "", new(differences, ["a  # why"], ["b  # why", "a  # why"]));
        Is("...one taken off", differences, new(differences, ["a  # why", "b  # why"], ["b  # why"]));
        Is("a saved name gone, in other places, one more", "MoanVoice", new(promised + "settings.txt", ["# a comment", "[Preset]", "MoanOn MoanVoice", "MoanRate"], ["[Preset]", "MoanRate MoanOn", "MoanNew"]));
        Is("a slot's id gone, another's label changed", "main:kiss", new(promised + "quickbar.txt", ["Fun | main:kiss | Kiss", "Fun | main:fight | Fight"], ["Fun | main:fight | Fighting"]));
        Is("a saved name gone from presets, still in a section", "MoanOn", new(promised + "settings.txt", ["[Preset]", "MoanOn", "[Section 3]", "MoanOn MoanRate"], ["[Preset]", "[Section 3]", "MoanRate MoanOn"]));
        var both = Since.Against([new(promised + "settings.txt", ["[Preset]", "MoanOn CumEyes"], ["[Preset]", "MoanOn"]), new(promised + "neither.txt", ["# why", "Windows"], ["# why", "Windows CumEyes"])], "");
        Program.Check("...one that went from one list into the other isn't gone", both.All(c => c.Ok), string.Join(" / ", both.Where(c => !c.Ok).Select(c => c.Saw)));
        Program.Check("the checks changed: told", Since.Against([new(structure + "Shape.cs", ["a"], ["b"])], "").Any(c => c.Ok && $"{c.Saw}" == "Shape.cs"));
    }
}
