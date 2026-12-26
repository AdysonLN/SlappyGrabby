using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace GrabbySlappy;

internal readonly record struct PartialPiece(string Equip, int Id, int Variant, int Race);

// ---------------------------------------------------------------- a mod's meta.json (what its options change)

internal sealed record MetaEdit(bool Imc, string ObjectType, string Slot, int Id, int Variant, ushort Mask, string Attribute, int GenderRace, bool Shown);

internal sealed class MetaOption {
    public string Name = string.Empty;
    public Guid Id;
    public int Priority, Index, Changes;          // (Changes: its meta edits, any kind)
    public bool Conditional, Disable, OnlyMeta;   // (OnlyMeta: no files or swaps - switching it changes attributes and the like only)
    public bool Duplicate;                        // (another option in its group has its name)
    public ushort Mask;                           // (an IMC group's option: the attributes it flips)
    public readonly List<MetaEdit> Edits = new();
}

internal sealed class MetaGroup {
    public string Name = string.Empty, Type = string.Empty;
    public Guid Id;
    public int Priority, Index;
    public bool Conditional;
    public readonly HashSet<string> Duplicates = new(StringComparer.Ordinal);   // (option names used twice in it)
    public readonly List<MetaOption> Options = new();
    public readonly List<List<MetaEdit>> Containers = new();   // (a Combining group: the meta edits of each combination)
    // an IMC group: the item it's for, its starting attributes
    public string ImcType = string.Empty, ImcSlot = string.Empty;
    public int ImcId = -1, ImcVariant = -1;
    public bool AllVariants;
    public ushort DefaultMask;
    public bool ImcFor(PartialPiece piece) => ImcType == "Equipment" && ImcSlot == piece.Equip && ImcId == piece.Id && (AllVariants || ImcVariant == piece.Variant);
}

internal sealed class ModMeta {
    public string Name = string.Empty;
    public readonly List<MetaGroup> Groups = new();
    public readonly List<MetaEdit> Default = new();
    public bool Unsure;                           // (two groups with one name: Penumbra reports only one's settings)

    /// <summary>Anything in it about the item's IMC attributes or that atrx_ attribute.</summary>
    public bool Mentions(PartialPiece piece, string attribute) {
        bool Edit(MetaEdit e) => e.Imc ? e.ObjectType == "Equipment" && e.Slot == piece.Equip && e.Id == piece.Id && e.Variant == piece.Variant : e.Attribute == attribute;
        return Default.Any(Edit) || Groups.Any(g => g.Type == "Imc" && g.ImcFor(piece) || g.Options.Any(o => o.Edits.Any(Edit)));
    }

    private static readonly ConcurrentDictionary<string, (DateTime Written, ModMeta? Meta)> modMetas = new();

    /// <summary>A mod's groups, options and meta edits (its meta.json; an old mod's group_*.json too) - kept until a file changes.</summary>
    internal static ModMeta? ReadModMeta(string folder) {
        var file = Path.Combine(folder, "meta.json");
        DateTime written;
        try {
            written = File.GetLastWriteTimeUtc(file);
            if(Directory.Exists(folder))
                foreach(var other in Directory.EnumerateFiles(folder, "*.json"))
                    if(Path.GetFileName(other) is var name && (name.StartsWith("group_", StringComparison.OrdinalIgnoreCase) || name.Equals("default_mod.json", StringComparison.OrdinalIgnoreCase))
                        && File.GetLastWriteTimeUtc(other) is var time && time > written) written = time;
        } catch(Exception) {
            return null;   // (its folder unreadable right now: that mod just isn't looked at)
        }
        if(modMetas.TryGetValue(folder, out var known) && known.Written == written) return known.Meta;
        ModMeta? meta = null;
        try {
            using var json = ParseJson(file);
            var top = json.RootElement;
            meta = new ModMeta { Name = MetaStr(top, "Name") };
            var groups = new List<JsonElement>();
            var olds = new List<JsonDocument>();
            try {
                if(top.TryGetProperty("Groups", out var list) && list.ValueKind == JsonValueKind.Array) groups.AddRange(list.EnumerateArray());
                else
                    // (an old mod: each group in its own file, the default part in another)
                    foreach(var groupFile in Directory.GetFiles(folder, "group_*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase)) {
                        olds.Add(ParseJson(groupFile));
                        groups.Add(olds[^1].RootElement);
                    }
                if(top.TryGetProperty("DefaultData", out var defaultData)) ReadEdits(defaultData, meta.Default, out _);
                else if(File.Exists(Path.Combine(folder, "default_mod.json"))) {
                    olds.Add(ParseJson(Path.Combine(folder, "default_mod.json")));
                    ReadEdits(olds[^1].RootElement, meta.Default, out _);
                }
                var groupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var g in groups) {
                    var group = new MetaGroup {
                        Name = MetaStr(g, "Name"), Type = MetaStr(g, "Type"), Priority = MetaNum(g, "Priority", 0), Index = meta.Groups.Count, Conditional = MetaHas(g, "Condition"),
                        Id = Guid.TryParse(MetaStr(g, "Id"), out var groupId) ? groupId : Guid.Empty,
                    };
                    if(!groupNames.Add(group.Name)) meta.Unsure = true;
                    if(group.Type == "Imc" && g.TryGetProperty("Identifier", out var id)) {
                        group.ImcType = MetaStr(id, "ObjectType");
                        group.ImcSlot = MetaStr(id, "EquipSlot");
                        group.ImcId = MetaNum(id, "PrimaryId", -1);
                        group.ImcVariant = MetaNum(id, "Variant", -1);
                        group.AllVariants = MetaFlag(g, "AllVariants");
                        group.DefaultMask = g.TryGetProperty("DefaultEntry", out var entry) ? (ushort)(MetaNum(entry, "AttributeMask", 0) & 0x3FF) : (ushort)0;
                    }
                    var optionNames = new HashSet<string>(StringComparer.Ordinal);
                    if(g.TryGetProperty("Options", out var options) && options.ValueKind == JsonValueKind.Array)
                        foreach(var o in options.EnumerateArray()) {
                            var option = new MetaOption {
                                Name = MetaStr(o, "Name"), Priority = MetaNum(o, "Priority", 0), Index = group.Options.Count, Conditional = MetaHas(o, "Condition"),
                                Disable = MetaFlag(o, "IsDisableSubMod"), Mask = (ushort)(MetaNum(o, "AttributeMask", 0) & 0x3FF),
                                OnlyMeta = !MetaNotEmpty(o, "Files") && !MetaNotEmpty(o, "FileSwaps"),
                                Id = Guid.TryParse(MetaStr(o, "Id"), out var optionId) ? optionId : Guid.Empty,
                            };
                            if(!optionNames.Add(option.Name)) group.Duplicates.Add(option.Name);
                            ReadEdits(o, option.Edits, out option.Changes);
                            group.Options.Add(option);
                        }
                    if(group.Type == "Combining" && g.TryGetProperty("Containers", out var containers) && containers.ValueKind == JsonValueKind.Array)
                        foreach(var c in containers.EnumerateArray()) {
                            group.Containers.Add(new List<MetaEdit>());
                            ReadEdits(c, group.Containers[^1], out _);
                        }
                    foreach(var option in group.Options) option.Duplicate = group.Duplicates.Contains(option.Name);
                    meta.Groups.Add(group);
                }
            } finally {
                foreach(var old in olds) old.Dispose();
            }
        } catch(Exception) {
            meta = null;   // (unreadable: that mod just isn't looked at)
        }
        modMetas[folder] = (written, meta);
        return meta;
    }

    internal static JsonDocument ParseJson(string file) {
        var bytes = File.ReadAllBytes(file);
        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;   // (a byte order mark)
        return JsonDocument.Parse(bytes.AsMemory(start), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
    }

    /// <summary>A container's IMC and Atr edits (the others only counted).</summary>
    internal static void ReadEdits(JsonElement container, List<MetaEdit> into, out int count) {
        count = 0;
        if(container.ValueKind != JsonValueKind.Object || !container.TryGetProperty("Manipulations", out var list) || list.ValueKind != JsonValueKind.Array) return;
        foreach(var m in list.EnumerateArray()) {
            count++;
            if(!m.TryGetProperty("Manipulation", out var x)) continue;
            switch(MetaStr(m, "Type")) {
                case "Imc" when x.TryGetProperty("Entry", out var entry):
                    into.Add(new MetaEdit(true, MetaStr(x, "ObjectType"), MetaStr(x, "EquipSlot"), MetaNum(x, "PrimaryId", -1), MetaNum(x, "Variant", -1),
                        (ushort)(MetaNum(entry, "AttributeMask", 0) & 0x3FF), string.Empty, 0, true));
                    break;
                case "Atr":
                    var slot = MetaStr(x, "Slot");
                    into.Add(new MetaEdit(false, string.Empty, slot == "Unknown" ? string.Empty : slot, MetaNum(x, "Id", -1), 0, 0, MetaStr(x, "Attribute"),
                        MetaNum(x, "GenderRaceCondition", 0), MetaFlag(x, "Entry")));
                    break;
            }
        }
    }

    internal static string MetaStr(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    internal static int MetaNum(JsonElement e, string name, int fallback) {
        if(e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return fallback;
        if(v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return (int)n;
        if(v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s)) return s;   // (some writers put ids as text)
        return fallback;
    }

    internal static bool MetaFlag(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    internal static bool MetaHas(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    internal static bool MetaNotEmpty(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) &&
        (v.ValueKind == JsonValueKind.Object && v.EnumerateObject().Any() || v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0);
}
