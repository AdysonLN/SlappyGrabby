using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>Equipment slot, primary ID, variant, and race code identifying one worn gear item.</summary>
internal readonly record struct PartialPiece(string Equip, int Id, int Variant, int Race);

// ---------------------------------------------------------------- a mod's meta.json (what its options change)

/// <summary>One IMC attribute or atrx visibility edit declared by a Penumbra mod option.</summary>
internal sealed record MetaEdit(bool Imc, string ObjectType, string Slot, int Id, int Variant, ushort Mask, string Attribute, int GenderRace, bool Shown);

/// <summary>One option within a Penumbra mod group with its priority, bitmask, and meta edits.</summary>
internal sealed class MetaOption {
    public required string Name { get; init; }
    public Guid Id { get; init; }
    public int Priority { get; init; }
    public int Index { get; init; }
    public int Changes { get; init; }     // (its meta edits, any kind)
    public bool Conditional { get; init; }
    public bool Disable { get; init; }
    public bool OnlyMeta { get; init; }   // (no files or swaps - switching it changes attributes and the like only)
    public ushort Mask { get; init; }     // (an IMC group's option: the attributes it flips)
    public required IReadOnlyList<MetaEdit> Edits { get; init; }
}

/// <summary>One option group from a Penumbra mod's metadata, including its type, options, and IMC target.</summary>
internal sealed class MetaGroup {
    public required string Name { get; init; }
    public required string Type { get; init; }
    public Guid Id { get; init; }
    public int Priority { get; init; }
    public int Index { get; init; }
    public bool Conditional { get; init; }
    public required IReadOnlySet<string> Duplicates { get; init; }   // (option names used twice in it)
    public required IReadOnlyList<MetaOption> Options { get; init; }
    public required IReadOnlyList<IReadOnlyList<MetaEdit>> Containers { get; init; }   // (a Combining group: the meta edits of each combination)
    // an IMC group: the item it's for, its starting attributes
    public required string ImcType { private get; init; }
    public required string ImcSlot { private get; init; }
    public int ImcId { get; init; }
    public int ImcVariant { private get; init; }
    public bool AllVariants { private get; init; }
    public ushort DefaultMask { get; init; }
    public bool ImcFor(PartialPiece piece) => ImcType == "Equipment" && ImcSlot == piece.Equip && ImcId == piece.Id && (AllVariants || ImcVariant == piece.Variant);
}

/// <summary>Cached parsed metadata for a Penumbra mod folder used to find options that hide gear attributes.</summary>
internal sealed class ModMeta {
    private readonly List<MetaGroup> groups = new();
    private readonly List<MetaEdit> defaults = new();
    public string Name { get; }
    public IReadOnlyList<MetaGroup> Groups => groups;
    public IReadOnlyList<MetaEdit> Default => defaults;
    public bool Unsure { get; private set; }   // (two groups with one name: Penumbra reports only one's settings)

    private ModMeta(string name) => Name = name;

    /// <summary>Anything in it about the item's IMC attributes or that atrx_ attribute.</summary>
    public bool Mentions(PartialPiece piece, string attribute) {
        bool Edit(MetaEdit e) => e.Imc ? e.ObjectType == "Equipment" && e.Slot == piece.Equip && e.Id == piece.Id && e.Variant == piece.Variant : e.Attribute == attribute;
        return Default.Any(Edit) || Groups.Any(g => g.Type == "Imc" && g.ImcFor(piece) || g.Options.Any(o => o.Edits.Any(Edit)));
    }

    private readonly record struct MetaFile(string Name, DateTime Written, long Size);
    private static readonly ConcurrentDictionary<string, (MetaFile[] Files, ModMeta? Meta)> modMetas = new();

    /// <summary>A mod's groups, options and meta edits (its meta.json; an old mod's group_*.json too) - kept until a file changes.</summary>
    internal static ModMeta? ReadModMeta(string folder) {
        var file = Path.Combine(folder, "meta.json");
        MetaFile[] files;
        try {
            // (a group can change or go away while meta.json is still the newest file)
            files = new DirectoryInfo(folder).EnumerateFiles("*.json")
                .Where(f => f.Name.Equals("meta.json", StringComparison.OrdinalIgnoreCase) || f.Name.StartsWith("group_", StringComparison.OrdinalIgnoreCase)
                    || f.Name.Equals("default_mod.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Select(f => new MetaFile(f.Name, f.LastWriteTimeUtc, f.Length)).ToArray();
        } catch(Exception) {
            return null;   // (its folder unreadable right now: that mod just isn't looked at)
        }
        if(modMetas.TryGetValue(folder, out var known) && known.Files.AsSpan().SequenceEqual(files)) return known.Meta;
        ModMeta? meta = null;
        try {
            using var json = ParseJson(file);
            var top = json.RootElement;
            meta = new ModMeta(MetaStr(top, "Name"));
            var groups = new List<JsonElement>();
            var olds = new List<JsonDocument>();
            try {
                if(top.TryGetProperty("Groups", out var list) && list.ValueKind == JsonValueKind.Array) groups.AddRange(list.EnumerateArray());
                else
                    // (an old mod: each group in its own file, the default part in another)
                    foreach(var groupFile in files) {
                        if(!groupFile.Name.StartsWith("group_", StringComparison.OrdinalIgnoreCase)) continue;
                        olds.Add(ParseJson(Path.Combine(folder, groupFile.Name)));
                        groups.Add(olds[^1].RootElement);
                    }
                if(top.TryGetProperty("DefaultData", out var defaultData)) ReadEdits(defaultData, meta.defaults, out _);
                else if(File.Exists(Path.Combine(folder, "default_mod.json"))) {
                    olds.Add(ParseJson(Path.Combine(folder, "default_mod.json")));
                    ReadEdits(olds[^1].RootElement, meta.defaults, out _);
                }
                var groupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var g in groups) {
                    var type = MetaStr(g, "Type");
                    JsonElement id = default;
                    var imc = type == "Imc" && g.TryGetProperty("Identifier", out id);
                    var duplicates = new HashSet<string>(StringComparer.Ordinal);
                    var choices = new List<MetaOption>();
                    var combinations = new List<IReadOnlyList<MetaEdit>>();
                    var group = new MetaGroup {
                        Name = MetaStr(g, "Name"), Type = type, Priority = MetaNum(g, "Priority", 0), Index = meta.groups.Count, Conditional = MetaHas(g, "Condition"),
                        Id = Guid.TryParse(MetaStr(g, "Id"), out var groupId) ? groupId : Guid.Empty,
                        Duplicates = duplicates, Options = choices, Containers = combinations,
                        ImcType = MetaStr(id, "ObjectType"), ImcSlot = MetaStr(id, "EquipSlot"),
                        ImcId = MetaNum(id, "PrimaryId", -1), ImcVariant = MetaNum(id, "Variant", -1),
                        AllVariants = imc && MetaFlag(g, "AllVariants"),
                        DefaultMask = imc && g.TryGetProperty("DefaultEntry", out var entry) ? (ushort)(MetaNum(entry, "AttributeMask", 0) & 0x3FF) : (ushort)0,
                    };
                    if(!groupNames.Add(group.Name)) meta.Unsure = true;
                    var optionNames = new HashSet<string>(StringComparer.Ordinal);
                    if(g.TryGetProperty("Options", out var options) && options.ValueKind == JsonValueKind.Array)
                        foreach(var o in options.EnumerateArray()) {
                            var edits = new List<MetaEdit>();
                            ReadEdits(o, edits, out var changes);
                            var option = new MetaOption {
                                Name = MetaStr(o, "Name"), Priority = MetaNum(o, "Priority", 0), Index = choices.Count, Conditional = MetaHas(o, "Condition"),
                                Disable = MetaFlag(o, "IsDisableSubMod"), Mask = (ushort)(MetaNum(o, "AttributeMask", 0) & 0x3FF),
                                OnlyMeta = !MetaNotEmpty(o, "Files") && !MetaNotEmpty(o, "FileSwaps"),
                                Id = Guid.TryParse(MetaStr(o, "Id"), out var optionId) ? optionId : Guid.Empty,
                                Edits = edits, Changes = changes,
                            };
                            if(!optionNames.Add(option.Name)) duplicates.Add(option.Name);
                            choices.Add(option);
                        }
                    if(group.Type == "Combining" && g.TryGetProperty("Containers", out var containers) && containers.ValueKind == JsonValueKind.Array)
                        foreach(var c in containers.EnumerateArray()) {
                            var edits = new List<MetaEdit>();
                            ReadEdits(c, edits, out _);
                            combinations.Add(edits);
                        }
                    meta.groups.Add(group);
                }
            } finally {
                foreach(var old in olds) old.Dispose();
            }
        } catch(Exception) {
            meta = null;   // (unreadable: that mod just isn't looked at)
        }
        modMetas[folder] = (files, meta);
        return meta;
    }

    private static JsonDocument ParseJson(string file) {
        var bytes = File.ReadAllBytes(file);
        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;   // (a byte order mark)
        return JsonDocument.Parse(bytes.AsMemory(start), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
    }

    /// <summary>A container's IMC and Atr edits (the others only counted).</summary>
    private static void ReadEdits(JsonElement container, List<MetaEdit> into, out int count) {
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

    private static string MetaStr(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static int MetaNum(JsonElement e, string name, int fallback) {
        if(e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return fallback;
        if(v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return (int)n;
        if(v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s)) return s;   // (some writers put ids as text)
        return fallback;
    }

    private static bool MetaFlag(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static bool MetaHas(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    private static bool MetaNotEmpty(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) &&
        (v.ValueKind == JsonValueKind.Object && v.EnumerateObject().Any() || v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0);
}
