using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrabbySlappy.Tests;

/// <summary>What others hold this plugin to, read off the built dll: each a list of names and what's there under them.</summary>
internal static class Contract {
    // ---- what's saved

    /// <summary>Every type written to a file: its fields and properties, and what they are on a new one. (Settings are saved with the
    /// types' full names in them: moved to another namespace or out of a class, a file from before can't be read.)</summary>
    public static SortedDictionary<string, string> Types() {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<Type>();
        Walk(Headless.SettingsType);
        foreach(var name in new[] { "CharacterSync", "CodePin", "CountsFile+Kept" }) if((Headless.Dll.GetType("GrabbySlappy." + name) ?? Headless.Dll.GetType("GrabbySlappy.Plugin+" + name)) is { } file) Walk(file);
        return found;

        void Walk(Type type) {
            if(type.IsArray) { Walk(type.GetElementType()!); return; }
            foreach(var inner in type.GetGenericArguments()) Walk(inner);
            if(type.Assembly != Headless.Dll || !seen.Add(type)) return;
            var name = Show.Type(type);
            found[name] = type.IsEnum ? "enum" : type.IsValueType ? "struct" : "class";
            if(type.IsEnum) { foreach(var one in type.GetFields(BindingFlags.Static | BindingFlags.Public)) found[$"{name}.{one.Name}"] = Convert.ToInt64(one.GetRawConstantValue()).ToString(); return; }
            var (fresh, again) = (New(type), New(type));
            foreach(var member in type.GetMembers(BindingFlags.Instance | BindingFlags.Public).OrderBy(m => m.Name)) {
                var (of, value) = member switch {
                    FieldInfo f => (f.FieldType, (Func<object, object?>)f.GetValue),
                    PropertyInfo { GetMethod: not null } p when p.GetIndexParameters().Length == 0 && p.Name != "EqualityContract" => (p.PropertyType, p.GetValue),
                    _ => (null, null),
                };
                if(of == null) continue;
                var text = fresh == null ? "" : Show.Value(value!(fresh));
                if(fresh != null && text != Show.Value(value!(again!))) text = "another each time";
                found[$"{name}.{member.Name}"] = Show.Type(of) + (member is PropertyInfo ? " (property)" : "") + (member.GetCustomAttributes().Any(a => a.GetType().Name is "JsonIgnoreAttribute" or "NonSerializedAttribute") ? " (not saved)" : "") +
                    (type.GetMethod("ShouldSerialize" + member.Name) != null ? " (saved at times)" : "") + " = " + text;
                Walk(of);
            }
        }
        static object? New(Type type) { try { return Activator.CreateInstance(type, true); } catch(MissingMethodException) { return null; } }
    }

    // ---- what's sent by its number

    private static readonly string[] Lists = ["PlapFamilies", "MoanFamilies", "JiggleStyleNames", "JiggleStyles", "LooseStyles", "FightMoves", "Deaths", "Poses", "Order", "KissPacks", "BjSuckNames", "BjGagNames", "GestureNames",
        "SignKeys", "DuoNames", "RemotePatternNames", "RemoteToyNames", "ToyPatternNames", "Toys", "LeashSkins", "PoseActions", "DpsNames"];
    private static readonly string[] Enums = ["ZoneKind", "Gesture", "DuoKind", "DuoStage", "ToyForm"];

    /// <summary>The lists pairs go by the number of: more can come at the end, never in between.</summary>
    public static SortedDictionary<string, string> Orders() {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var types = Headless.Dll.GetTypes().Where(t => t.FullName!.StartsWith("GrabbySlappy") && !t.ContainsGenericParameters).ToArray();
        void List(string name, IEnumerable list) { var i = 0; foreach(var one in list) found[$"{name}[{i++:000}]"] = Short(Show.Value(one, true)); }
        foreach(var name in Lists) {
            var all = types.SelectMany(t => t.GetFields(Headless.Any | BindingFlags.DeclaredOnly)).Where(f => f.IsStatic && Show.Name(f) == name && typeof(IEnumerable).IsAssignableFrom(f.FieldType) &&
                (name != "Order" || f.DeclaringType!.Name != "BallShapes")).ToArray();   // (the ways of carrying. A dart board's numbers aren't said to anybody)
            if(all.Length == 0) found[name] = "gone";
            foreach(var one in all) List(all.Length == 1 ? name : one.DeclaringType!.Name + "." + name, (IEnumerable)one.GetValue(null)!);
        }
        List("ZoneDef.All", (IEnumerable)Headless.Field(Headless.Dll.GetType("GrabbySlappy.ZoneDef")!, "All")!.GetValue(null)!);
        foreach(var name in Enums) foreach(var type in types.Where(t => t.IsEnum && t.Name == name)) foreach(var one in Enum.GetValues(type)) found[$"{name}[{Convert.ToInt64(one):000}]"] = one.ToString()!;
        // (faces: by a number of their own)
        foreach(var style in (IEnumerable)(Headless.Dll.GetType("GrabbySlappy.ExpressionStyles") ?? Headless.PluginType).GetProperty("ExprStyles", Headless.Any)!.GetValue(null)!) found[$"ExprStyles[{Get(style, "Id"):000}]"] = Show.Value(Get(style, "Name"));
        var looks = Headless.Field(Headless.Dll.GetType("GrabbySlappy.IdleExpressions") ?? Headless.PluginType, "IdleLooks")!.GetValue(null)!;
        foreach(DictionaryEntry look in (IDictionary)Get(looks, "Value")!) found[$"IdleLooks[{look.Key:0000}]"] = Short(Show.Value(look.Value, true));
        // (how the phone's held: which of its numbers is which - and what's not said, as it's no other than these)
        var pose = Headless.Dll.GetType("GrabbySlappy.PhonePose")!;
        float[] Slots(object of) => (float[])pose.GetMethod("ToSync")!.Invoke(of, null)!;
        var plain = Slots(Activator.CreateInstance(pose)!);
        foreach(var f in pose.GetFields().Where(f => !f.IsStatic)) {
            var one = Activator.CreateInstance(pose)!;
            f.SetValue(one, f.GetValue(one) switch { float v => v + 1, bool v => !v, var v => v });
            var now = Slots(one);
            for(var i = 0; i < now.Length; i++) if(now[i] != plain[i]) found[$"PhonePose.ToSync[{i:000}]"] = f.Name;
        }
        foreach(var set in new[] { "WireMe", "WireSeen" }) List("PhonePose." + set, Slots(pose.GetMethod(set, Headless.Any)!.Invoke(null, null)!));
        return found;

        static object? Get(object of, string name) => of.GetType().GetProperty(name, Headless.Any)!.GetValue(of);
        // (hundreds of turns: that they're the same ones)
        static string Short(string text) => text.Length <= 300 ? text : text[..60] + "... " + Hash(text);
    }

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    // ---- settings gone for by their names, in a text

    public const string NoSuch = "NO SUCH SETTING";

    /// <param name="source">Where the source is (null: only what's in the dll).</param>
    public static SortedDictionary<string, string> Names(Headless h, string? source) {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        void Of(string list, string name) {
            var plain = Regex.Replace(name.StartsWith("M:") ? name[2..] : name, @"\[\d+\]$", "");
            found[$"{list}.{name}"] = Headless.SettingsType.GetField(plain) is { } f ? Show.Type(f.FieldType) : NoSuch;
        }
        foreach(var list in new[] { "DpsPresetFields", "GposeOnlyFields" }) foreach(string name in (IEnumerable)Headless.Field(Headless.PluginType, list)!.GetValue(null)!) Of(list, name);
        foreach(DictionaryEntry section in (IDictionary)Headless.Field(Headless.Dll.GetType("GrabbySlappy.DpsReset") ?? Headless.PluginType, "DpsSectionResets")!.GetValue(null)!) foreach(string name in (IEnumerable)section.Value!) Of($"DpsSectionResets[{section.Key}]", name);
        foreach(FieldInfo f in (IEnumerable)Headless.Field(Headless.PluginType, "CountFields")!.GetValue(null)!) Of("CountFields", f.Name);
        // (the keys: each a number of its own, to see which it goes by)
        var keys = Headless.SettingsType.GetFields().Where(f => !f.IsStatic && f.FieldType == typeof(int) && f.Name.EndsWith("Key")).ToArray();
        for(var i = 0; i < keys.Length; i++) keys[i].SetValue(h.Settings, 5000 + i);
        h.Call("NoteCombos");
        foreach(var set in (int[])h.Get("combosSet")!) Of("KeyCombos", set >= 5000 ? keys[set - 5000].Name : set.ToString());
        if(source != null) foreach(Match name in Regex.Matches(System.IO.File.ReadAllText(System.IO.Path.Combine(source, "DpsSounds.cs")), "\"(Snd\\w+(Volume|Far))\"")) {
            Of("DpsSounds", name.Groups[1].Value);
            if(name.Groups[2].Value == "Volume") Of("DpsSounds", name.Groups[1].Value.Replace("Volume", "On"));   // (made of the other there)
        }
        return found;
    }

    // ---- what other plugins call

    /// <summary>Each name with its types, and what's answered to a question out of GPose with nobody near.</summary>
    public static SortedDictionary<string, string> Ipc(Headless h) {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach(var (name, (types, answers)) in h.Ipc) {
            found[name] = (answers == null ? "event " : answers.Method.ReturnType == typeof(void) ? "action " : "function ") + string.Join(", ", types.Select(Show.Type));
            if(answers != null && answers.Method.ReturnType != typeof(void) && answers.Method.GetParameters().Length == 0) Ask(name["GrabbySlappy.".Length..]);
        }
        void Ask(string name, params object[] args) {
            if(h.Ipc.GetValueOrDefault("GrabbySlappy." + name).Answers is not { } answers) return;
            var asked = $"GrabbySlappy.{name}({string.Join(", ", args.Select(a => Show.Value(a)))})";
            object? told;
            try { told = answers.DynamicInvoke(args); } catch(Exception ex) { found[asked] = "! " + (ex.InnerException ?? ex).Message; return; }
            // (a list of what there is: each on its own)
            if(told is string json && json.StartsWith('[') && JsonSerializer.Deserialize<JsonElement[]>(json) is { Length: > 0 } list) for(var i = 0; i < list.Length; i++)
                found[$"{asked}[{(list[i].TryGetProperty("key", out var key) ? key.GetString() : i.ToString("00"))}]"] = list[i].GetRawText();
            else found[asked] = Show.Value(told);
        }
        for(var action = -1; action <= 15; action++) { Ask("Gpose.Kinds", action); Ask("Gpose.Link.OptionsSchema", action); }
        Ask("Gpose.Link.Add", 201, 202, 0, 0);
        Ask("Gpose.Link.Add", -1, 9999, 0, 0);
        Ask("Gpose.Link.Options", 201, 202, 0);
        Ask("Gpose.Link.SetOptions", 201, 202, 0, "{}");
        Ask("Gpose.Link.AlignPoints", 201, 202, 0);
        Ask("Gpose.Actor.Settings", 201);
        Ask("Gpose.Actor.SetSettings", 201, "{}");
        Ask("Gpose.Actor.State", -5);
        Ask("Dps.Pose.Add", 201, 202, 0);
        Ask("Dps.Pose.Remove", 201, 202, 99);
        Ask("Dps.Live.Start", 0, 9999, false, false);
        Ask("Dps.Live.End", 0, 9999, false);
        Ask("Dps.SetSpeed", 1.5f);
        Ask("Dps.SetSpeed", float.NaN);
        Ask("Heart.Press", 4);
        Ask("Anim.Send", new[] { "TESTAPAL22" }, 1, "Invented", "{}");
        Ask("Anim.Paced", 3);
        return found;
    }

    // ---- settings from before

    /// <summary>What a start makes of settings of that version: all as they come, and with every switch the other way round.</summary>
    public static SortedDictionary<string, string> Migrations() {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var fields = Headless.SettingsType.GetFields().Where(f => !f.IsStatic && !f.IsLiteral).ToArray();
        foreach(var version in new[] { 0, 40, 48, 49, 50, 51 }) foreach(var turned in new[] { false, true }) {
            var settings = Activator.CreateInstance(Headless.SettingsType)!;
            Headless.SettingsType.GetProperty("Version")?.SetValue(settings, version);
            Headless.SettingsType.GetField("Version")?.SetValue(settings, version);
            if(turned) foreach(var f in fields) if(f.FieldType == typeof(bool)) f.SetValue(settings, !(bool)f.GetValue(settings)!);
            var before = fields.ToDictionary(f => f.Name, f => Show.Value(f.GetValue(settings)));
            var h = Headless.Start(settings);
            var case_ = $"{version:00}.{(turned ? "turned" : "plain")}";
            found[case_] = "now " + Show.Value(Headless.SettingsType.GetProperty("Version")?.GetValue(h.Settings) ?? Headless.SettingsType.GetField("Version")?.GetValue(h.Settings));
            foreach(var f in fields) if(f.Name != "Version" && Show.Value(f.GetValue(h.Settings)) is var after && after != before[f.Name]) found[$"{case_}.{f.Name}"] = $"{before[f.Name]} -> {after}";
        }
        return found;
    }
}
