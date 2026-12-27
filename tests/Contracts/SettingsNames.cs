using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrabbySlappy.Tests;

// Names read as text can fall out of a list without a build noticing. Keep the order too, especially in saved presets.
internal static class SettingsNames {
    internal static void Run(string here, string source, bool write, Action<string, IReadOnlyList<string>, string> check) {
        var h = Headless.Start();
        var wrong = new List<string>();
        var lines = new List<string>();
        void Keep(string name, IEnumerable<string> names) {
            lines.Add($"[{name}]");
            foreach(var row in names.Chunk(8)) lines.Add(string.Join(" ", row));
        }

        var preset = Headless.SettingsFields("DpsPresetFields").Cast<string>().ToArray();
        var pose = Headless.SettingsFields("GposeOnlyFields").Cast<string>().ToArray();
        if(!pose.Take(preset.Length).SequenceEqual(preset)) wrong.Add("GPose must restore the whole preset");
        Keep("Preset", preset);
        Keep("GPose additions", pose.Skip(preset.Length));
        var settings = Headless.SettingsType;
        var defaults = Activator.CreateInstance(settings)!;
        // (this array starts out null until the styles are asked for)
        Headless.Kind("Jiggles")!.GetMethod("JigglePartStyles", Headless.Any)!.Invoke(null, [defaults]);
        void Field(string spec) {
            var name = spec.StartsWith("M:") ? spec[2..] : spec;
            var at = name.IndexOf('[');
            var field = settings.GetField(at < 0 ? name : name[..at]);
            if(field is not { IsStatic: false, IsInitOnly: false }) { wrong.Add(spec); return; }
            if(at >= 0 && (field.GetValue(defaults) is not Array a || !name.EndsWith(']') ||
               !int.TryParse(name.AsSpan(at + 1, name.Length - at - 2), out var i) || i < 0 || i >= a.Length))
                wrong.Add($"{spec}: no such element");
            var type = field.FieldType.GetElementType() ?? field.FieldType;
            if(type != typeof(int) && type != typeof(float) && type != typeof(bool) && type != typeof(Vector3) &&
               type != Headless.Kind("HandStroke") && type != Headless.Kind("DpsHole")) wrong.Add($"{spec}: {type}");
        }
        foreach(var name in pose) Field(name);
        // (a non-default value and a spot, so ignoring the saved text can't pass)
        Headless.Set(defaults, "DpsSpeed", 1.25f);
        h.Call("HoleIn", defaults, 0);
        var savedText = (string)h.Call("dpsPresets.DpsPresetSave|DpsPresetSave", defaults)!;
        using var doc = JsonDocument.Parse(savedText);
        if(!doc.RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(preset.Append("CagesOn")))
            wrong.Add("the saved preset's names or their order changed");
        var loaded = Headless.New("Settings");
        h.Call("dpsPresets.DpsPresetLoad|DpsPresetLoad", Headless.New("DpsPreset", ("Settings", savedText)), loaded);
        if(!savedText.Equals(h.Call("dpsPresets.DpsPresetSave|DpsPresetSave", loaded))) wrong.Add("the preset changed when loaded and saved again");

        var sections = (Dictionary<int, string[]>)Headless.Field(Headless.Kind("DpsReset")!, "DpsSectionResets")!.GetValue(null)!;
        foreach(var (index, specs) in sections.OrderBy(s => s.Key)) {
            Keep($"Section {index}", specs);
            foreach(var spec in specs) Field(spec);
        }

        var (arrows, hand) = Arrows(source);
        Keep("Arrows", arrows.Order(StringComparer.Ordinal));
        Keep("Hand", hand.Order(StringComparer.Ordinal));
        foreach(var spec in arrows) Field(spec);
        foreach(var name in hand)
            if(Headless.Kind("HandStroke")!.GetField(name) is not { IsStatic: false, IsInitOnly: false } part ||
               (part.FieldType != typeof(int) && part.FieldType != typeof(float))) wrong.Add($"HandStroke.{name}");
        var sounds = Sounds(source).ToArray();
        Keep("Sounds", sounds);
        foreach(var name in sounds)
            if(settings.GetField(name)?.FieldType != (name.EndsWith("On") ? typeof(bool) : typeof(float))) wrong.Add(name);
        SectionResets(h, source, sections, arrows.Concat(sounds), wrong);

        var counts = (FieldInfo[])Headless.Field(Headless.Dll.GetType("GrabbySlappy.StatCounts") ?? Headless.PluginType, "CountFields")!.GetValue(null)!;
        Keep("Counts", counts.Select(f => f.Name));
        foreach(var f in counts)
            if(f.DeclaringType != settings || f.IsStatic || f.FieldType != typeof(int)) wrong.Add(f.Name);
        var support = Headless.Kind("SupportSettings")!;
        var may = (string[])Headless.Field(support, "May")!.GetValue(null)!;
        Keep("Support", may);
        var values = (object?[])support.GetMethod("Of", Headless.Any)!.Invoke(null, [defaults])!;
        for(var i = 0; i < may.Length; i++) if(values[i] == null && Nullable.GetUnderlyingType(Headless.Field(settings, may[i])!.FieldType) == null) wrong.Add($"support log: {may[i]}");

        Bindings(wrong);
        Keep("Profile", Profile(h, wrong));
        var file = Path.Combine(here, "settings.txt");
        if(write && wrong.Count == 0) File.WriteAllLines(file, lines);
        else {
            var was = File.ReadAllLines(file);
            for(var i = 0; i < Math.Max(was.Length, lines.Count); i++)
                if(was.ElementAtOrDefault(i) != lines.ElementAtOrDefault(i)) {
                    wrong.Add($"settings.txt line {i + 1}: {lines.ElementAtOrDefault(i)} (was {was.ElementAtOrDefault(i)})");
                    break;
                }
        }
        check("settings read by name are there, of the right kind and in order", wrong, $"{lines.Count} lines");

        // (kept by hand: writing the lists must never put a new setting in neither without a decision)
        var neither = File.ReadLines(Path.Combine(here, "neither.txt")).Where(l => !l.StartsWith('#'))
            .SelectMany(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var placed = preset.Concat(pose.Skip(preset.Length)).Concat(neither).ToArray();
        const BindingFlags saved = BindingFlags.Instance | BindingFlags.Public;
        var all = settings.GetFields(saved).Select(f => f.Name).Concat(settings.GetProperties(saved).Select(p => p.Name)).ToArray();
        var missing = all.Except(placed).Select(n => $"unclassified: {n}").Concat(placed.Except(all).Select(n => $"gone: {n}"))
            .Concat(placed.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => $"twice: {g.Key}"));
        check("each setting is in a preset, GPose alone or neither", missing.ToArray(), $"{all.Length} settings");
    }

    private static void SectionResets(Headless h, string source, Dictionary<int, string[]> sections, IEnumerable<string> drawn, List<string> wrong) {
        var reset = sections.Values.SelectMany(s => s).Select(s => s.StartsWith("M:") ? s[2..] : s).ToHashSet();
        foreach(var name in drawn.Distinct())
            if(!reset.Contains(name) && !reset.Contains(name.Split('[')[0])) wrong.Add($"no section resets {name}");

        // Some controls have no arrow of their own, like the choice of style in a cage.
        string Editor(string file, string start, string end = "\n}") {
            var text = File.ReadAllText(Path.Combine(source, file + ".cs"));
            var from = text.IndexOf(start, StringComparison.Ordinal);
            return text[from..text.IndexOf(end, from, StringComparison.Ordinal)];
        }
        var editors = Editor("OptionsWindow", "class DpsPages") + Editor("OptionsWindow", "class DpsShaftPage") +
            Editor("OptionsWindow", "class FaceRows") + Editor("Knot", "class KnotRows") + Editor("DpsSoundRows", "class DpsSoundRows") +
            Editor("Dangle", "bool DrawDangleParts", "\n    }") + Editor("HandDps", "bool HandDpsSettings", "\n    }");
        var fields = Regex.Matches(editors, @"ref (?:config|mainConfig|yours)\.(?<field>\w+)|config\.(?<field>\w+)\s*\^?=(?!=)")
            .Select(m => m.Groups["field"].Value).Append("HandStrokes");
        foreach(var name in fields.Except(reset.Select(s => s.Split('[')[0]))) wrong.Add($"no section resets {name}");

        // Both openings show the same switch. These controls belong to you even when an actor has a profile.
        foreach(var (index, name, changed) in new (int, string, object)[] {
            (6, "HolesFit", false), (7, "HolesFit", false), (14, "HeartHideWithUi", false),
            (12, "CumOn", false), (13, "CageSquirt", true), (13, "CageSquirtStyle", 1),
        }) {
            var mine = Activator.CreateInstance(Headless.SettingsType)!;
            var field = Headless.SettingsType.GetField(name)!;
            var usual = field.GetValue(mine);
            field.SetValue(mine, changed);
            if((bool)h.Call("DpsSectionIsDefault", index, mine, mine)!) wrong.Add($"section {index} missed {name}");
            h.Call("DpsSectionReset", index, mine, null);
            if(!Equals(field.GetValue(mine), changed)) wrong.Add($"section {index} reset {name} on an actor");
            h.Call("DpsSectionReset", index, mine, mine);
            if(!Equals(field.GetValue(mine), usual)) wrong.Add($"section {index} didn't reset {name}");
        }
    }

    private static void Bindings(List<string> wrong) {
        var settings = Headless.New("Settings");
        var names = ("Key GroupKey HandLockKey UpDownMirrorKey HoldHandsKey LetGoKey UndressKey KissKey CrouchKey LeftHandKey RightHandKey SlideKey " +
                     "CarryKey LeashKey LipKissKey HugKey ToysStopKey PhoneAimKey ClimaxKey CumKey CumAimKey MilkKey TailDragKey ToyMotionKey").Split(' ');
        var seen = new HashSet<int>();
        foreach(var option in (IEnumerable)Headless.Field(Headless.Kind("OptionsWindow")!, "Catalog")!.GetValue(null)!) {
            object? Part(string name) => option.GetType().GetProperty(name)!.GetValue(option);
            if(Part("Key") is not { } key) continue;
            var number = (int)key.GetType().GetProperty("Number")!.GetValue(key)!;
            var id = (string)Part("Id")!;
            if(!seen.Add(number) || names.ElementAtOrDefault(number - 1) != id) wrong.Add($"binding {number}: {id}");
            var value = 5000 + number;
            ((Delegate)Part("Write")!).DynamicInvoke(settings, (float)value);
            if(!Equals(Headless.SettingsType.GetField(id)?.GetValue(settings), value) || !Equals(((Delegate)Part("Read")!).DynamicInvoke(settings), (float)value))
                wrong.Add($"binding {number} didn't read and write {id}");
        }
        if(seen.Count != names.Length) wrong.Add($"{seen.Count} bindings, expected {names.Length}");
    }

    // Some keys name a spot, a hand, a bit or one part of a colour. Ask the actual setter and reader about those too.
    private static IEnumerable<string> Profile(Headless h, List<string> wrong) {
        var own = Activator.CreateInstance(Headless.SettingsType)!;
        foreach(var field in (IEnumerable)h.Call("MakeIpcProfileFields")!) {
            object Part(string name) => field.GetType().GetProperty(name)!.GetValue(field)!;
            var key = (string)Part("Key");
            var member = Headless.SettingsType.GetField(char.ToUpperInvariant(key[0]) + key[1..]);
            var set = (Delegate)Part("Set");
            var get = (Delegate)Part("Get");
            foreach(var end in new[] { "Min", "Max" }) {
                var value = (double)Part(end);
                set.DynamicInvoke(own, value);
                if(get.DynamicInvoke(own) is not double got || got != value) wrong.Add($"IPC: {key} at {end}");
                // (faces keep an id but are chosen by their place in the list)
                if(member != null && key is not ("faceStyle" or "faceGiverStyle") && Convert.ToDouble(member.GetValue(own)) != value)
                    wrong.Add($"IPC: {key} didn't set {member.Name}");
            }
            yield return key;
        }
    }

    internal static IEnumerable<string> Sounds(string source) {
        var rows = File.ReadAllText(Path.Combine(source, "DpsSoundRows.cs"));
        foreach(Match m in Regex.Matches(rows, @"(?:""|nameof\(Settings\.)(Snd\w+(?:Volume|On|Far))(?:""|\))"))
            yield return m.Groups[1].Value;
    }

    // The arrows have no table. Include the names handed on through the face and sound rows.
    private static (List<string>, List<string>) Arrows(string source) {
        var arrows = new List<string>();
        var hand = new List<string>();
        foreach(var path in Directory.EnumerateFiles(source, "*.cs")) foreach(var line in File.ReadLines(path)) {
            if(!line.Contains("ResetIcon") && !line.Contains("DrawFaceRole(") && !line.Contains("soundRows.Far(")) continue;
            if(line.Contains("volumeField")) continue;   // (Sounds above)
            var call = Regex.Replace(line, @"\{nameof\(Settings\.(\w+)\)\}", "$1");
            call = Regex.Replace(call, @"nameof\((?:Settings|HandStroke)\.(\w+)\)", "\"$1\"");
            foreach(Match m in Regex.Matches(call, @"""(\w+(?:\[(?:\d+|\{j\}|\{slot\})\])?)""")) {
                var name = m.Groups[1].Value;
                if(line.Contains("DrawFaceRole(") && !name.StartsWith("Face")) continue;
                if(line.Contains("ResetIconOf(")) hand.Add(name);
                else if(name.Contains("{j}")) for(var j = 0; j < 3; j++) arrows.Add(name.Replace("{j}", j.ToString()));
                else if(name.Contains("{slot}")) {
                    // (one per bit in Dangle.cs, bit 2 unused)
                    for(var slot = 0; slot < 11; slot++) if(slot != 2) arrows.Add(name.Replace("{slot}", slot.ToString()));
                } else arrows.Add(name);
            }
        }
        return (arrows, hand);
    }
}
