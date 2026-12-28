using System;
using System.Collections.Generic;
using System.Linq;
// (a mod's temporary setting as Penumbra reports it: Inherit - following the parent collections' settings -, the rest stored)
using TempSetting = (bool Inherit, bool Enabled, int Priority, System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> Options);

namespace GrabbySlappy;

// the gear model as worn, to weigh a pick by: its attribute names, those on now, its clothing pieces (each submesh's
// attributes; skin ones left out) other than the one under the hand, and its IMC attribute letter
internal sealed record PartialModel(string[] Names, uint On, uint[] Pieces, char Letter);

// the options switched (your collection may change before redress): whose setting each went into - ours, or
// Glamourer's -, whether that setting inherited from the parent collections before, and the setting right after
internal sealed record PartialSwitch(Guid Collection, string Mod, string ModName, Guid GroupId, string Group, Guid OptionId, string Option, bool On,
    string? Previous, Guid PreviousId, string Source, bool Inherit, TempSetting? After);
/// <summary>Action to take on redress for a temporary Penumbra mod option switched during partial undressing.</summary>
internal enum PutBack { Nothing, SwitchBack, Tell }

/// <summary>Inspects worn gear attributes and picks the least-intrusive Penumbra mod option that hides a piece.</summary>
internal static class ModOptions {
    internal const int PartialKey = -2771;          // (our temporary settings' key: redress removes only these)
    internal const string PartialSource = "Slappy & Grabby";                       // (the name Penumbra shows on our temporary settings)
    // whose temporary settings an option can be switched inside, by the name Penumbra shows: Penumbra never tells a
    // setting's key, so ours, Glamourer's own (its PenumbraSubscriber; "Glamourer": its builds before 2025-02) and
    // Penumbra's own window's ("yourself", key 0: TemporaryModSettings.OwnSource)
    private static readonly Dictionary<string, int> PartialOwners = new() {
        [PartialSource] = PartialKey, ["Glamourer (Automation)"] = -1610, ["Glamourer (Manually)"] = -6160, ["Glamourer"] = -1610, ["yourself"] = 0,
    };

    internal static bool TryPartialKey(string holder, out int key) => PartialOwners.TryGetValue(holder, out key);

    /// <summary>The model to weigh a pick by: its clothing pieces other than the one under the hand (each distinct set of
    /// submesh attributes that can be hidden; skin ones left out).</summary>
    internal static PartialModel WeighModel(Ape.DecodedModel mdl, uint parts, uint on, char letter) {
        var pieces = new HashSet<uint>();
        // A switch can show a piece that's hidden now, even a whole mesh.
        foreach(var mesh in mdl.Meshes.Span) {
            if(IsBodySkinMaterial(mesh.Material)) continue;
            foreach(var other in mesh.Parts.Span)
                if(other.Attributes != 0 && other.Attributes != parts) pieces.Add(other.Attributes);
        }
        return new PartialModel(mdl.Attributes.ToArray(), on, pieces.ToArray(), letter);
    }

    /// <summary>An .imc file's attributes for one part (head 0 .. feet 4) and variant. Penumbra's ImcFile: the default
    /// block, then one per variant, an entry of 6 bytes per part; the attributes in the u16 at +2.</summary>
    internal static ushort? ImcMask(byte[]? data, int part, int variant) {
        if(data == null || data.Length < 4 || part < 0 || variant < 0) return null;
        var count = BitConverter.ToUInt16(data, 0);
        var partMask = BitConverter.ToUInt16(data, 2);
        if((partMask & (1 << part)) == 0 || variant > count) return null;
        var at = 4 + (variant * BitCount(partMask) + part) * 6 + 2;
        return at + 2 <= data.Length ? (ushort)(BitConverter.ToUInt16(data, at) & 0x3FF) : null;
    }

    /// <summary>A piece's attributes something can switch off: the gear's variant ones (atr_tv_a..j for a top) and
    /// Penumbra's atrx_ ones.</summary>
    internal static List<string> Switchable(Ape.DecodedModel mdl, uint parts, char letter) {
        var switchable = new List<string>();
        for(var b = 0; b < mdl.Attributes.Length && b < 32; b++) {
            if((parts & (1u << b)) == 0) continue;
            var name = mdl.Attributes.Span[b];
            if(name.StartsWith("atrx_", StringComparison.Ordinal) ||
               name.Length == 8 && name.StartsWith($"atr_{letter}v_", StringComparison.Ordinal) && name[7] is >= 'a' and <= 'j') switchable.Add(name);
        }
        return switchable;
    }

    internal const long PieceCost = 10000;   // (one other piece hidden or shown outweighs any number of other edits)

    /// <summary>Which option: every enabled mod's say on the piece (as set now), then each option of theirs with no files
    /// or swaps switched - a Multi / IMC one on or off, a Single group's choice to another such option - kept if the
    /// piece ends up hidden once the mods' priorities have had their say. The one hiding or showing the fewest other
    /// pieces of the model wins, then the one with the fewest other changes. Single groups: only with the model.</summary>
    internal static (string Mod, string ModName, string Group, Guid GroupId, string Option, Guid OptionId, bool On, bool NamesSafe, string Attribute, string? Previous, Guid PreviousId,
        long Cost)? PickOption(Dictionary<string, (ModMeta Meta, int Priority, Dictionary<string, List<string>> Options, bool Temporary)> mods, PartialPiece piece,
        List<string> switchable, HashSet<string> locked, ushort? vanilla, PartialModel? model) {
        (string, string, string, Guid, string, Guid, bool, bool, string, string?, Guid, long)? pick = null;
        var pickCost = long.MaxValue;
        // (every mod's say on one attribute, as set now)
        var saysFor = new Dictionary<string, Dictionary<string, (int Priority, ushort? Imc, bool?[] Atr)>>();
        Dictionary<string, (int Priority, ushort? Imc, bool?[] Atr)> Says(string attribute) {
            if(saysFor.TryGetValue(attribute, out var known)) return known;
            var says = new Dictionary<string, (int Priority, ushort? Imc, bool?[] Atr)>();
            foreach(var (dir, mod) in mods) {
                var (imc, atr) = ModSay(mod.Meta, (g, o) => IsOn(mod.Options, g, o), piece, attribute);
                if(imc != null || atr.Any(a => a != null)) says[dir] = (mod.Priority, imc, atr);
            }
            return saysFor[attribute] = says;
        }
        foreach(var attribute in switchable) {
            var bit = attribute.StartsWith("atrx_", StringComparison.Ordinal) ? -1 : attribute[7] - 'a';
            var says = Says(attribute);
            var (hiddenNow, maskNow) = Decide(says, null, 0, null, new bool?[6], bit, vanilla);
            if(hiddenNow) continue;   // (the mods say it's hidden already, yet it's drawn: can't tell what would hide it)
            foreach(var (dir, mod) in mods) {
                if(mod.Meta.Unsure || locked.Contains(dir) || !mod.Meta.Mentions(piece, attribute)) continue;
                // (an option named twice in a group can't be told apart by name: the whole mod's settings sent back by
                // name - only done when Penumbra's by-id switch isn't there - would only be safe with none of those on)
                var namesSafe = !mod.Meta.Groups.Any(g => g.Duplicates.Count > 0 && g.Options.Any(o => g.Duplicates.Contains(o.Name) && IsOn(mod.Options, g, o)));
                void Weigh(MetaGroup group, MetaOption option, bool on, MetaOption? previous) {
                    bool On(MetaGroup g, MetaOption o) =>
                        g != group ? IsOn(mod.Options, g, o) : previous != null ? o == option : o == option ? on : IsOn(mod.Options, g, o);
                    var (imc, atr) = ModSay(mod.Meta, On, piece, attribute);
                    var (hidden, mask) = Decide(says, dir, mod.Priority, imc, atr, bit, vanilla);
                    if(!hidden) return;
                    // (the fewest other pieces hidden or shown, then the fewest other changes: other IMC attributes, other
                    // edits in the option - or in the one it replaces)
                    var (hides, shows) = model != null ? OtherPiecesChanged(model, piece, mod.Meta, On, dir, mod.Priority, maskNow, mask, vanilla, Says) : (0, 0);
                    // (a Single group's choice only to one that takes things off: one showing another piece is another
                    // look - Muse+'s nail shapes - and without the model that can't be told)
                    if(previous != null && (model == null || shows > 0)) return;
                    var cost = (long)Math.Max(0, option.Changes - 1) + (previous?.Changes ?? 0) + PieceCost * (hides + shows);
                    if(bit >= 0) cost += BitCount((uint)((maskNow ?? 0x3FF) ^ (mask ?? 0x3FF)) & 0x3FFu & ~(1u << bit));
                    if(cost >= pickCost) return;
                    pickCost = cost;
                    pick = (dir, mod.Meta.Name, group.Name, group.Id, option.Name, option.Id, on, namesSafe, attribute, previous?.Name, previous?.Id ?? Guid.Empty, cost);
                }
                foreach(var group in mod.Meta.Groups) {
                    if(group.Conditional) continue;
                    if(group.Type is "Multi" or "Imc") {
                        foreach(var option in group.Options) {
                            if(option.Disable || group.Duplicates.Contains(option.Name) || !option.OnlyMeta) continue;
                            var wasOn = IsOn(mod.Options, group, option);
                            if(option.Conditional && !wasOn) continue;   // (one with a condition: only switched off - on, it might not apply)
                            Weigh(group, option, !wasOn, null);
                        }
                    } else if(group.Type == "Single") {
                        // (from one option with no files to another: one with files chosen now would lose them)
                        var chosen = group.Options.FirstOrDefault(o => IsOn(mod.Options, group, o));
                        if(chosen is not { OnlyMeta: true } || group.Duplicates.Contains(chosen.Name)) continue;
                        foreach(var option in group.Options)
                            if(option != chosen && !option.Disable && !group.Duplicates.Contains(option.Name) && !option.Conditional && option.OnlyMeta) Weigh(group, option, true, chosen);
                    }
                }
            }
        }
        return pick;
    }

    /// <summary>How many of the model's other clothing pieces an option switch hides, and shows: its IMC attributes as
    /// the item's IMC entry changes, its atrx_ ones as the mods' say on each changes, everything else as it is now.</summary>
    private static (int Hides, int Shows) OtherPiecesChanged(PartialModel model, PartialPiece piece, ModMeta meta, Func<MetaGroup, MetaOption, bool> on, string dir, int priority,
        ushort? maskNow, ushort? maskAfter, ushort? vanilla, Func<string, Dictionary<string, (int Priority, ushort? Imc, bool?[] Atr)>> says) {
        var after = model.On;
        for(var k = 0; k < model.Names.Length && k < 32; k++) {
            var name = model.Names[k];
            if(name.Length == 8 && name.StartsWith($"atr_{model.Letter}v_", StringComparison.Ordinal) && name[7] is >= 'a' and <= 'j') {
                if(maskNow is { } now && maskAfter is { } then && ((now ^ then) & (1 << (name[7] - 'a'))) != 0) after ^= 1u << k;
            } else if(name.StartsWith("atrx_", StringComparison.Ordinal)) {
                var (hiddenNow, _) = Decide(says(name), null, 0, null, new bool?[6], -1, vanilla);
                var (imc, atr) = ModSay(meta, on, piece, name);
                var (hiddenAfter, _) = Decide(says(name), dir, priority, imc, atr, -1, vanilla);
                if(hiddenNow != hiddenAfter) after = hiddenAfter ? after & ~(1u << k) : after | (1u << k);
            }
        }
        bool Drawn(uint part, uint shown) => (part & ~shown) == 0;
        return (model.Pieces.Count(p => Drawn(p, model.On) && !Drawn(p, after)), model.Pieces.Count(p => !Drawn(p, model.On) && Drawn(p, after)));
    }

    private static int BitCount(uint v) => System.Numerics.BitOperations.PopCount(v);

    /// <summary>For the log when no option is found: the piece as looked up, each attribute's say now and every mod
    /// naming it (or the item at all) with how the lookup saw it.</summary>
    internal static string ExplainMiss(Dictionary<string, (ModMeta Meta, int Priority, Dictionary<string, List<string>> Options, bool Temporary)> mods,
        PartialPiece piece, List<string> switchable, HashSet<string> locked, ushort? vanilla) {
        var parts = new List<string> { $"{piece.Equip} e{piece.Id:D4} v{piece.Variant} race {piece.Race}, {mods.Count} mods on, game's own IMC {vanilla?.ToString() ?? "-"}" };
        string Seen(string dir) {
            var (meta, priority, _, temporary) = mods[dir];
            return $"{meta.Name} p{priority}{(temporary ? " temp" : "")}{(locked.Contains(dir) ? " LEFT ALONE" : "")}{(meta.Unsure ? " UNSURE" : "")}";
        }
        foreach(var attribute in switchable) {
            var bit = attribute.StartsWith("atrx_", StringComparison.Ordinal) ? -1 : attribute[7] - 'a';
            var says = new Dictionary<string, (int Priority, ushort? Imc, bool?[] Atr)>();
            foreach(var (dir, mod) in mods) {
                var (imc, atr) = ModSay(mod.Meta, (g, o) => IsOn(mod.Options, g, o), piece, attribute);
                if(imc != null || atr.Any(a => a != null)) says[dir] = (mod.Priority, imc, atr);
            }
            var (hiddenNow, maskNow) = Decide(says, null, 0, null, new bool?[6], bit, vanilla);
            var naming = mods.Keys.Where(dir => mods[dir].Meta.Mentions(piece, attribute))
                .Select(dir => $"{Seen(dir)} says {(says.TryGetValue(dir, out var say) ? say.Imc?.ToString() ?? string.Join("", say.Atr.Select(a => a switch { true => '1', false => '0', _ => '-' })) : "-")}");
            parts.Add($"{attribute}: hidden now {hiddenNow} (mask {maskNow?.ToString() ?? "-"}), mods naming it: {string.Join(", ", naming)}");
        }
        // (the item in another slot or variant only: a wrong item id or variant read off the model would show here)
        bool Item(MetaEdit e) => e.Imc && e.Id == piece.Id;
        var elsewhere = mods.Keys.Where(dir => mods[dir].Meta is var m && !switchable.Any(a => m.Mentions(piece, a))
            && (m.Default.Any(Item) || m.Groups.Any(g => g.Type == "Imc" && g.ImcId == piece.Id || g.Options.Any(o => o.Edits.Any(Item)))));
        parts.Add($"e{piece.Id:D4} elsewhere: {string.Join(", ", elsewhere.Select(Seen))}");
        return string.Join(" | ", parts);
    }

    /// <summary>Whether the piece ends up hidden, with one mod's say swapped (null: as now), and the item's IMC attributes
    /// then. Penumbra: an IMC entry goes to the mod with the highest priority (none: the game's own); atrx_ entries the
    /// same per how specific they are, the most specific one deciding (none: shown). Two mods of one priority saying
    /// different things: which one wins depends on the order Penumbra loaded them in - can't tell, not hidden.</summary>
    private static (bool Hidden, ushort? Imc) Decide(Dictionary<string, (int Priority, ushort? Imc, bool?[] Atr)> says, string? swapped, int swappedPriority,
        ushort? swappedImc, bool?[] swappedAtr, int bit, ushort? vanilla) {
        ushort? imc = null;
        var imcPriority = int.MinValue;
        var imcTied = false;
        var atr = new bool?[6];
        var atrPriority = new int[6];
        var atrTied = new bool[6];
        void Add(int priority, ushort? i, bool?[] a) {
            if(i is { } m) {
                if(imc == null || priority > imcPriority) { imc = m; imcPriority = priority; imcTied = false; }
                else if(priority == imcPriority && bit >= 0 && ((m ^ imc.Value) & (1 << bit)) != 0) imcTied = true;
            }
            for(var r = 0; r < 6; r++) {
                if(a[r] is not { } v) continue;
                if(atr[r] == null || priority > atrPriority[r]) { atr[r] = v; atrPriority[r] = priority; atrTied[r] = false; }
                else if(priority == atrPriority[r] && v != atr[r]) atrTied[r] = true;
            }
        }
        foreach(var (dir, say) in says) if(dir != swapped) Add(say.Priority, say.Imc, say.Atr);
        if(swapped != null) Add(swappedPriority, swappedImc, swappedAtr);
        if(bit >= 0) return (!imcTied && (imc ?? vanilla) is { } mask && (mask & (1 << bit)) == 0, imc ?? vanilla);
        for(var r = 0; r < 6; r++) if(atr[r] != null) return (!atrTied[r] && atr[r] == false, imc ?? vanilla);
        return (false, imc ?? vanilla);
    }

    /// <summary>One mod's own say on the piece with these options on: its IMC attributes for the item (null: none) and
    /// its entries for that atrx_ attribute by how specific they are (0 most). Penumbra's order inside a mod: groups by
    /// priority (the later first on a tie), options by priority, the mod's default part last; the first to name a thing has it.</summary>
    private static (ushort? Imc, bool?[] Atr) ModSay(ModMeta meta, Func<MetaGroup, MetaOption, bool> on, PartialPiece piece, string attribute) {
        ushort? imc = null;
        var atr = new bool?[6];
        void Take(MetaEdit e) {
            if(e.Imc) {
                if(imc == null && e.ObjectType == "Equipment" && e.Slot == piece.Equip && e.Id == piece.Id && e.Variant == piece.Variant) imc = e.Mask;
                return;
            }
            if(e.Attribute != attribute) return;
            var rank = AtrRank(e, piece);
            if(rank >= 0 && atr[rank] == null) atr[rank] = e.Shown;
        }
        foreach(var group in meta.Groups.OrderByDescending(g => g.Priority).ThenByDescending(g => g.Index)) {
            if(group.Type == "Imc") {
                if(imc != null || !group.ImcFor(piece) || group.Options.Any(o => o.Disable && on(group, o))) continue;
                var mask = group.DefaultMask;
                foreach(var o in group.Options) if(!o.Disable && on(group, o)) mask ^= o.Mask;
                imc = (ushort)(mask & 0x3FF);
                continue;
            }
            if(group.Type == "Combining") {
                // (one data set per combination of options on)
                var combination = 0;
                foreach(var o in group.Options) if(o.Index < 31 && on(group, o)) combination |= 1 << o.Index;
                if(combination < group.Containers.Count) foreach(var e in group.Containers[combination]) Take(e);
                continue;
            }
            if(group.Type is not ("Single" or "Multi")) continue;
            foreach(var o in group.Options.Where(o => on(group, o)).OrderByDescending(o => o.Priority).ThenBy(o => o.Index))
                foreach(var e in o.Edits) Take(e);
        }
        foreach(var e in meta.Default) Take(e);
        return (imc, atr);
    }

    /// <summary>How specific an atrx_ entry is for the piece (Penumbra's order: slot + item + race, slot + item, slot +
    /// race, race, slot, everything); -1: not for it.</summary>
    private static int AtrRank(MetaEdit e, PartialPiece piece) {
        bool slot = e.Slot.Length > 0, id = e.Id >= 0, race = e.GenderRace != 0;
        if(slot && e.Slot != piece.Equip || id && (!slot || e.Id != piece.Id) || race && e.GenderRace != piece.Race) return -1;
        return slot ? id ? race ? 0 : 1 : race ? 2 : 4 : race ? 3 : 5;
    }

    private static bool IsOn(Dictionary<string, List<string>> options, MetaGroup group, MetaOption option) {
        foreach(var (name, on) in options)
            if(string.Equals(name, group.Name, StringComparison.OrdinalIgnoreCase)) return on.Contains(option.Name);
        return false;
    }

    /// <summary>Whether a mod's temporary setting is one an option can't be switched inside: Penumbra said no (a key
    /// above 0), its owner's key isn't known, or it's someone else's and Penumbra can't switch one option (no presets).</summary>
    internal static bool LeftAlone(int code, string holder, bool presets) =>
        code != 0 || !PartialOwners.ContainsKey(holder) || !presets && holder != PartialSource;

    /// <summary>What redress does with one switched option, from the mod's temporary setting now: switch it back when
    /// that setting is still just as we left it (ours aside: they go with our key); tell when it has changed since with
    /// the option still switched, or Penumbra hides it from us (a key above 0); else nothing - the setting's gone, the
    /// option's back, or it inherits now (what's stored isn't in effect).</summary>
    internal static PutBack PutBackStep(int code, TempSetting? held, string holder, PartialSwitch s, out int key) {
        key = 0;
        if(code == 19) return PutBack.Tell;
        if(code != 0 || held is not { } now || holder == PartialSource || now.Inherit || !IsSwitched(now.Options, s)) return PutBack.Nothing;
        return holder == s.Source && TryPartialKey(holder, out key) && s.After is { } after && SameSetting(now, after) ? PutBack.SwitchBack : PutBack.Tell;
    }

    /// <summary>Whether that option is still as we switched it, in a temporary setting's options.</summary>
    private static bool IsSwitched(Dictionary<string, List<string>> options, PartialSwitch s) {
        foreach(var (group, on) in options)
            if(string.Equals(group, s.Group, StringComparison.OrdinalIgnoreCase)) return on.Contains(s.Option) == s.On;
        return !s.On;
    }

    private static bool SameSetting(TempSetting a, TempSetting b) {
        if(a.Inherit != b.Inherit || a.Enabled != b.Enabled || a.Priority != b.Priority || a.Options.Count != b.Options.Count) return false;
        foreach(var (group, on) in a.Options)
            if(!b.Options.TryGetValue(group, out var other) || !on.ToHashSet().SetEquals(other)) return false;
        return true;
    }
}
