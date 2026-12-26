using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
// (a mod's temporary setting as Penumbra reports it: Inherit - following the parent collections' settings -, the rest stored)
using TempSetting = (bool Inherit, bool Enabled, int Priority, System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> Options);

namespace GrabbySlappy;

// Partial undressing (the Undress tab's "Allow partial undressing" - a setting of whoever is being undressed): before
// they're asked, the piece of gear under the hand is looked up (the outermost shown piece the hand rests on, from the
// models as worn) and, if one of their mods has an option that hides just that piece - the gear's own IMC attributes
// (atr_tv_b...) or Penumbra's atrx_ ones - that option is switched as a Penumbra temporary setting instead of the whole
// slot coming off ("... wants to take off PART OF your top"). /slappy redress and unloading take ours back off.
//   - only the one being undressed needs this: the hand's spot already comes with the hand ("c", RemoteHands.cs).
//   - no redraw: Penumbra / the sync plugin pick the setting change up.
//   - options with no files or swaps only: a Multi or IMC group's option switched, or a Single group's choice changed
//     from one such option to another; gear slots only.
//   - of the options that hide the piece, the one that hides or shows the fewest other pieces of that gear wins (a
//     cape over the shoulders: "cape off" over "shoulders off", which takes the cape with it); skin pieces don't count
//     (mods hide and show those to swap body parts). None: the whole slot.
//   - a mod your Glamourer design or Penumbra's own window turned on (a temporary setting): the option's switched
//     inside that setting, which stays theirs, and switched back on redress if nothing has changed that setting since;
//     another plugin's temporary setting (its key can't be known): that mod's left alone.
public sealed partial class Plugin {
    private const int PartialKey = -2771;          // (our temporary settings' key: redress removes only these)
    // the character's gear models (0 head ... 4 feet): Penumbra's slot name, Glamourer's slot, the IMC attribute letter
    private static readonly (string Equip, int Slot, char Letter)[] GearModels = { ("Head", 3, 'm'), ("Body", 4, 't'), ("Hands", 5, 'g'), ("Legs", 7, 'd'), ("Feet", 8, 's') };
    internal static readonly Regex SkinMaterial = new(@"mt_c\d{4}b\d{4}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal sealed class PartialLookup {
        public DateTime AskedAt, StartedAt = DateTime.UtcNow;
        public int Slot;                               // (the slot asked for: what comes off when no part is found)
        public volatile bool Done;
        public bool GaveUp;                            // (took too long: the ask went on as a whole-slot one)
        public PartialOption? Found;
        public bool Agreed;                            // (a pair's ask agreed to before it came: goes ahead once looked up)
    }

    /// <summary>A mod option that hides the piece under the hand: switched on (or off) as a temporary setting.</summary>
    /// Previous: a Single group's choice before (null: a Multi / IMC option switched on or off).
    internal sealed record PartialOption(int Slot, int Model, string Mod, string ModName, string Group, Guid GroupId, string Option, Guid OptionId, bool On, bool NamesSafe,
        string Attribute, string File, string[] Attributes, string? Previous, Guid PreviousId);

    // the gear model as worn, to weigh a pick by: its attribute names, those on now, its clothing pieces (each submesh's
    // attributes; skin ones left out) other than the one under the hand, and its IMC attribute letter
    internal sealed record PartialModel(string[] Names, uint On, uint[] Pieces, char Letter);

    internal readonly record struct PartialPiece(string Equip, int Id, int Variant, int Race);

    private readonly Dictionary<string, PartialLookup> partialLookups = new();   // pairs' asks: by their sync code
    private PartialLookup? partialSelf;                                           // your own undress key
    // the options switched (your collection may change before redress): whose setting each went into - ours, or
    // Glamourer's -, whether that setting inherited from the parent collections before, and the setting right after
    internal sealed record PartialSwitch(Guid Collection, string Mod, string ModName, Guid GroupId, string Group, Guid OptionId, string Option, bool On,
        string? Previous, Guid PreviousId, string Source, bool Inherit, TempSetting? After);
    internal enum PutBack { Nothing, SwitchBack, Tell }
    private readonly List<PartialSwitch> partialSwitches = new();
    private const string PartialSource = "Slappy & Grabby";                       // (the name Penumbra shows on our temporary settings)
    // whose temporary settings an option can be switched inside, by the name Penumbra shows: Penumbra never tells a
    // setting's key, so ours, Glamourer's own (its PenumbraSubscriber; "Glamourer": its builds before 2025-02) and
    // Penumbra's own window's ("yourself", key 0: TemporaryModSettings.OwnSource)
    private static readonly Dictionary<string, int> PartialOwners = new() {
        [PartialSource] = PartialKey, ["Glamourer (Automation)"] = -1610, ["Glamourer (Manually)"] = -6160, ["Glamourer"] = -1610, ["yourself"] = 0,
    };
    private (int Model, string Attribute, string File, string[] Attributes, DateTime Until)? partialWatch;   // (logs whether the piece went)

    /// <summary>Every frame: your own undress key's lookup done - that part off, or the whole slot; and the log line
    /// saying whether the piece really went.</summary>
    private void UpdatePartialUndress() {
        if(partialSelf is { } stale && (DateTime.UtcNow - stale.StartedAt).TotalSeconds > 15) partialSelf = null;   // (not handled in time: the plugin was off)
        if(partialSelf is { } mine && (mine.Done || (DateTime.UtcNow - mine.StartedAt).TotalSeconds > 10)) {
            partialSelf = null;
            if(!(mine.Done && mine.Found is { } part && SwitchPart(part, "you"))) TakeOff(mine.Slot, "you");
        }
        if(partialWatch is { } watch && Objects.LocalPlayer is { } self) {
            var hidden = PieceHidden(self.Address, watch.Model, watch.File, watch.Attributes, watch.Attribute);
            if(hidden == true || DateTime.UtcNow > watch.Until) {
                partialWatch = null;
                if(hidden == true) Log.Trace("undress", $"partial: {watch.Attribute} is hidden now");
                else Log.Warning($"[undress] partial: {watch.Attribute} still drawn after 5 s (another mod wins, or the change wasn't loaded)");
            }
        }
    }

    /// <summary>(A pair's ask:) still looking up which piece their hand is on - started the first time it's seen.</summary>
    private bool PartialWaiting(RemotePlayer remote, nint self) {
        if(!config.PartialUndress || !UndressSlotKnown(remote.UndressWanted)) return false;
        if(!partialLookups.TryGetValue(remote.Uid, out var lookup) || lookup.AskedAt != remote.UndressAskedAt) {
            // their hand on you placed last - the one their ask is for; no spot clicked with it: the whole slot
            HandHold? hold = null;
            foreach(var h in remote.Hands)
                if(h is { Releasing: false } && h.Actor == self && (hold == null || h.PlacedAt > hold.PlacedAt)) hold = h;
            // (their spot isn't on your skin yet - it's being read again: a moment)
            if(hold is { ClickedVertex: < 0, ClickedRest: not null } && (DateTime.UtcNow - remote.UndressAskedAt).TotalSeconds < 3) return true;
            lookup = StartPartial(remote.UndressWanted, hold) ?? new PartialLookup { Done = true };
            lookup.AskedAt = remote.UndressAskedAt;
            lookup.Agreed = UndressWhitelisted(remote.Uid) || undressOnce.Contains(remote.Uid);
            partialLookups[remote.Uid] = lookup;
        }
        if(lookup.Done || lookup.GaveUp) return false;
        lookup.GaveUp = (DateTime.UtcNow - lookup.StartedAt).TotalSeconds > 10;
        return !lookup.GaveUp;
    }

    /// <summary>(A pair's ask:) agreed to before it came and being looked up: their hand leaving meanwhile doesn't call it
    /// off (without partial undressing it would have gone ahead at once).</summary>
    private bool PartialAgreed(RemotePlayer remote) =>
        config.PartialUndress && partialLookups.TryGetValue(remote.Uid, out var lookup) && lookup.AskedAt == remote.UndressAskedAt && lookup.Agreed;

    /// <summary>(A pair's ask:) the part found for it - null: none, the whole slot.</summary>
    private PartialOption? PartialFor(RemotePlayer remote) =>
        config.PartialUndress && partialLookups.TryGetValue(remote.Uid, out var lookup) && lookup.AskedAt == remote.UndressAskedAt && lookup.Done && !lookup.GaveUp ? lookup.Found : null;

    /// <summary>(A pair's ask, agreed to:) the part found for it off. False: none found - the whole slot it is.</summary>
    private bool TakePartOff(RemotePlayer remote, string by) =>
        PartialFor(remote) is { } part && partialLookups.Remove(remote.Uid) && SwitchPart(part, by);

    /// <summary>Starts looking up the piece the hand is on and a mod option hiding just it (the models and mods read in
    /// the background). Null: not looked up (partial undressing off, no spot clicked, Penumbra not there).</summary>
    private unsafe PartialLookup? StartPartial(int slot, HandHold? hold) {
        if(!config.PartialUndress || !UndressSlotKnown(slot) || Objects.LocalPlayer is not { } self) return null;
        if(hold is not { ClickedVertex: >= 0, ClickedCloud: { Done: true } cloud } || hold.ClickedVertex >= cloud.Vertices.Count) return null;
        var spot = cloud.Vertices[hold.ClickedVertex];
        if(spot.RestNormal.LengthSquared() < 1e-6f) return null;
        try {
            var character = (GameCharacter*)self.Address;
            var draw = character->GameObject.DrawObject;
            if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return null;
            var characterBase = (CharacterBase*)draw;
            // (the item drawn, as Glamourer reads it: the character's own gear record keeps the real gear under a glamour)
            var human = characterBase->GetModelType() == CharacterBase.ModelType.Human ? (Human*)characterBase : null;
            var objectIndex = character->GameObject.ObjectIndex;
            // the gear models as drawn now: file, what it stands in for, the pieces shown, the item's model id and variant
            var models = new List<(int Model, string File, string GamePath, uint Attributes, uint Shapes, ushort Id, byte Variant)>();
            for(var i = 0; i < GearModels.Length && i < characterBase->SlotCount; i++) {
                var model = characterBase->Models[i];
                if(model == null || model->ModelResourceHandle == null) continue;
                var name = ResourcePath(ref model->ModelResourceHandle->ResourceHandle.FileName);
                var bar = name.LastIndexOf('|');
                if(bar >= 0) name = name[(bar + 1)..];
                if(!name.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) continue;
                var worn = human != null ? (&human->Head)[i] : character->DrawData.Equipment((DrawDataContainer.EquipmentSlot)i);
                models.Add((i, name, Path.IsPathRooted(name) ? GamePathOf(name, objectIndex) : name, model->EnabledAttributeIndexMask, model->EnabledShapeKeyIndexMask, worn.Id, worn.Variant));
            }
            if(models.Count == 0) return null;
            // Penumbra: your collection, every mod's settings as they are now (temporary ones too), where the mods are
            var (_, _, (collection, _)) = Interface.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
            var (code, settings) = Interface.GetIpcSubscriber<Guid, bool, bool, int, (int, Dictionary<string, (bool, int, Dictionary<string, List<string>>, bool, bool)>?)>("Penumbra.GetAllModSettings")
                .InvokeFunc(collection, false, false, PartialKey);
            var root = Interface.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();
            if(code != 0 || settings == null || string.IsNullOrEmpty(root)) {
                Log.Warning($"[undress] partial: Penumbra's mod settings couldn't be read (code {code})");
                return null;
            }
            var lookup = new PartialLookup { Slot = slot };
            // (a temporary setting an option can't be switched inside: that mod's left alone)
            var presets = ApplyPresetIpc.HasFunction;
            var locked = new HashSet<string>();
            var temporary = new List<string>();   // (for the log when no option is found)
            foreach(var (dir, s) in settings) {
                if(!s.Item5 || !s.Item1) continue;   // (one that's off isn't looked at either: FindPartial)
                var (queried, _, holder) = QueryTemporary(collection, dir);
                var left = LeftAlone(queried, holder, presets);
                if(left) locked.Add(dir);
                temporary.Add($"{dir} (p{s.Item2}, '{holder}' {queried}{(left ? ", left alone" : "")})");
            }
            var why = $"presets {presets}; temporary settings: {string.Join("; ", temporary)}";
            var (at, facing, race, parents) = (spot.Rest, Vector3.Normalize(spot.RestNormal), cloud.Race, cloud.Parents);
            Background.Run("undressing looked up", stopping => {   // (what's found is taken off by a later frame: nothing to finish once there are none)
                try { lookup.Found = FindPartial(models, at, facing, race, parents, settings, root, locked, why, stopping); }
                catch(Exception ex) { Log.Warning($"[undress] partial: the lookup failed ({ex})"); }
                finally { lookup.Done = true; }
            });
            return lookup;
        } catch(Exception ex) {
            Log.Warning($"[undress] partial: couldn't start the lookup ({ex})");
            return null;
        }
    }

    /// <summary>The piece the hand rests on and the mod option that hides just it. Null: bare skin, the gear's main
    /// piece, or no option for it - the whole slot.</summary>
    private PartialOption? FindPartial(List<(int Model, string File, string GamePath, uint Attributes, uint Shapes, ushort Id, byte Variant)> models,
        Vector3 at, Vector3 facing, ushort race, Dictionary<string, string> parents,
        Dictionary<string, (bool Enabled, int Priority, Dictionary<string, List<string>> Options, bool Inherited, bool Temporary)> settings, string root, HashSet<string> locked,
        string why, CancellationToken stopping) {
        if(FindPiece(models, at, facing, race, parents) is not var (index, parts, mdl)) { Log.Information("[undress] partial: no gear under the hand - the whole slot"); return null; }
        var hit = models[index];
        var (equip, slot, letter) = GearModels[hit.Model];
        var switchable = Switchable(mdl, parts, letter);
        var where = $"{Path.GetFileName(hit.File)} {(switchable.Count > 0 ? string.Join("+", switchable) : "main piece")}";
        if(switchable.Count == 0) { Log.Information($"[undress] partial: hand on {where} - the whole slot"); return null; }
        var mods = new Dictionary<string, (ModMeta Meta, int Priority, Dictionary<string, List<string>> Options, bool Temporary)>();
        var unread = new List<string>();
        foreach(var (dir, s) in settings) {
            if(stopping.IsCancellationRequested) return null;
            if(!s.Enabled) continue;
            if(ReadModMeta(Path.Combine(root, dir)) is { } meta) mods[dir] = (meta, s.Priority, s.Options, s.Temporary);
            else unread.Add(dir);
        }
        var piece = new PartialPiece(equip, hit.Id, hit.Variant, race);
        var vanilla = VanillaImc(equip, hit.Id, hit.Variant);
        if(PickOption(mods, piece, switchable, locked, vanilla, WeighModel(mdl, parts, hit.Attributes, letter)) is not { } pick) {
            Log.Information($"[undress] partial: hand on {where} - no mod option hides it, the whole slot");
            Log.Information($"[undress] partial: why: {ExplainMiss(mods, piece, switchable, locked, vanilla)} | mods root '{root}', on but unreadable: {string.Join(", ", unread)} | {why}");
            return null;
        }
        Log.Information($"[undress] partial: hand on {where} - {pick.ModName} / {pick.Group} / {pick.Option} {(pick.On ? "on" : "off")}{(pick.Previous != null ? $" (was {pick.Previous})" : "")} hides {pick.Attribute}" +
            $" ({(pick.Cost >= PieceCost ? $"{pick.Cost / PieceCost} other piece(s) with it" : "nothing else")})");
        return new PartialOption(slot, hit.Model, pick.Mod, pick.ModName, pick.Group, pick.GroupId, pick.Option, pick.OptionId, pick.On, pick.NamesSafe, pick.Attribute, hit.File,
            mdl.Attributes, pick.Previous, pick.PreviousId);
    }

    /// <summary>The model to weigh a pick by: its clothing pieces other than the one under the hand (each distinct set of
    /// submesh attributes that can be hidden; skin ones left out).</summary>
    internal static PartialModel WeighModel(MdlReader mdl, uint parts, uint on, char letter) {
        var pieces = new HashSet<uint>();
        foreach(var mesh in mdl.Meshes)
            if(!SkinMaterial.IsMatch(mesh.Material)) foreach(var other in mesh.Pieces) if(other != 0 && other != parts) pieces.Add(other);
        return new PartialModel(mdl.Attributes, on, pieces.ToArray(), letter);
    }

    /// <summary>The game's own IMC attributes for the item (what's drawn when no mod has a say), null: unknown.</summary>
    private ushort? VanillaImc(string equip, int id, int variant) {
        try {
            return ImcMask(Data.GetFile($"chara/equipment/e{id:D4}/e{id:D4}.imc")?.Data, Array.FindIndex(GearModels, g => g.Equip == equip), variant);
        } catch(Exception) {
            return null;
        }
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

    /// <summary>Which piece: every shown cloth vertex of every gear model in front of the skin point (-6..15 cm along its
    /// facing, within 2.5 cm of that line, facing the same way), rest pose; the one furthest out is what the hand is on.
    /// Its model (into models) and its piece (submesh attributes).</summary>
    private (int Index, uint Parts, MdlReader Mdl)? FindPiece(List<(int Model, string File, string GamePath, uint Attributes, uint Shapes, ushort Id, byte Variant)> models,
        Vector3 at, Vector3 facing, ushort race, Dictionary<string, string> parents) {
        var bestT = float.MinValue;
        (int, uint, MdlReader)? best = null;
        for(var m = 0; m < models.Count; m++) {
            var gear = models[m];
            var bytes = ReadModelBytes(gear.File);
            if(bytes == null) continue;
            // (one damaged model: skipped - the others still looked through)
            MdlReader mdl;
            try { mdl = MdlReader.Read(bytes, shown: (gear.Attributes, gear.Shapes)); }
            catch(Exception ex) { Log.Warning($"[undress] partial: {System.IO.Path.GetFileName(gear.File)} unreadable ({ex.GetType().Name})"); continue; }
            // made for another race: reshaped onto this skeleton first, as the skin is (SkinReading.cs)
            var named = RaceDeformer.RaceOf(gear.GamePath.Length > 0 ? gear.GamePath : gear.File);
            var reshape = named != 0 ? raceDeformer?.For(race, named) : null;
            var reshapeCache = new Dictionary<string, RaceDeformer.Affine>();
            RaceDeformer.Affine ReshapeFor(string bone) {
                if(reshapeCache.TryGetValue(bone, out var found)) return found;
                string? up = bone;
                var guard = 0;
                found = RaceDeformer.Affine.Identity;
                while(up != null && guard++ < 64) {
                    if(reshape!.TryGetValue(up, out var listed)) { found = listed; break; }
                    up = parents.TryGetValue(up, out var parent) ? parent : null;
                }
                return reshapeCache[bone] = found;
            }
            foreach(var mesh in mdl.Meshes) {
                if(mesh.Hidden || SkinMaterial.IsMatch(mesh.Material)) continue;   // (nothing of it drawn; the body's skin in a gear model: not a piece)
                for(var i = 0; i < mesh.Vertices.Count && i < mesh.Parts.Count; i++) {
                    var (p, normal, slots, weights) = mesh.Vertices[i];
                    if(reshape != null) {
                        Vector3 pos = Vector3.Zero, turned = Vector3.Zero;
                        var total = 0f;
                        for(var k = 0; k < Math.Min(slots.Length, weights.Length); k++) {
                            if(weights[k] <= 0 || slots[k] >= mesh.Bones.Length) continue;
                            var a = ReshapeFor(mesh.Bones[slots[k]]);
                            pos += a.Apply(p) * weights[k];
                            turned += (a.Apply(normal) - a.Apply(Vector3.Zero)) * weights[k];
                            total += weights[k];
                        }
                        if(total > 0) { p = pos / total; normal = turned / total; }
                    }
                    var d = p - at;
                    var t = Vector3.Dot(d, facing);
                    if(t < -0.06f || t > 0.15f || t <= bestT) continue;
                    if(d.LengthSquared() - t * t > 0.025f * 0.025f) continue;
                    if(normal.LengthSquared() > 1e-6f && Vector3.Dot(normal, facing) < 0) continue;
                    bestT = t;
                    best = (m, mesh.Parts[i], mdl);
                }
            }
        }
        return best;
    }

    /// <summary>A piece's attributes something can switch off: the gear's variant ones (atr_tv_a..j for a top) and
    /// Penumbra's atrx_ ones.</summary>
    internal static List<string> Switchable(MdlReader mdl, uint parts, char letter) {
        var switchable = new List<string>();
        for(var b = 0; b < mdl.Attributes.Length && b < 32; b++) {
            if((parts & (1u << b)) == 0) continue;
            var name = mdl.Attributes[b];
            if(name.StartsWith("atrx_", StringComparison.Ordinal) ||
               name.Length == 8 && name.StartsWith($"atr_{letter}v_", StringComparison.Ordinal) && name[7] is >= 'a' and <= 'j') switchable.Add(name);
        }
        return switchable;
    }

    private const long PieceCost = 10000;   // (one other piece hidden or shown outweighs any number of other edits)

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
                var namesSafe = !mod.Meta.Groups.Any(g => g.Duplicates.Count > 0 && g.Options.Any(o => o.Duplicate && IsOn(mod.Options, g, o)));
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
                            if(option.Disable || option.Duplicate || !option.OnlyMeta) continue;
                            var wasOn = IsOn(mod.Options, group, option);
                            if(option.Conditional && !wasOn) continue;   // (one with a condition: only switched off - on, it might not apply)
                            Weigh(group, option, !wasOn, null);
                        }
                    } else if(group.Type == "Single") {
                        // (from one option with no files to another: one with files chosen now would lose them)
                        var chosen = group.Options.FirstOrDefault(o => IsOn(mod.Options, group, o));
                        if(chosen is not { OnlyMeta: true, Duplicate: false }) continue;
                        foreach(var option in group.Options)
                            if(option != chosen && !option.Disable && !option.Duplicate && !option.Conditional && option.OnlyMeta) Weigh(group, option, true, chosen);
                    }
                }
            }
        }
        return pick;
    }

    /// <summary>How many of the model's other clothing pieces an option switch hides, and shows: its IMC attributes as
    /// the item's IMC entry changes, its atrx_ ones as the mods' say on each changes, everything else as it is now.</summary>
    internal static (int Hides, int Shows) OtherPiecesChanged(PartialModel model, PartialPiece piece, ModMeta meta, Func<MetaGroup, MetaOption, bool> on, string dir, int priority,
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

    internal static int BitCount(uint v) => System.Numerics.BitOperations.PopCount(v);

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
    internal static (bool Hidden, ushort? Imc) Decide(Dictionary<string, (int Priority, ushort? Imc, bool?[] Atr)> says, string? swapped, int swappedPriority,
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
    internal static (ushort? Imc, bool?[] Atr) ModSay(ModMeta meta, Func<MetaGroup, MetaOption, bool> on, PartialPiece piece, string attribute) {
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
    internal static int AtrRank(MetaEdit e, PartialPiece piece) {
        bool slot = e.Slot.Length > 0, id = e.Id >= 0, race = e.GenderRace != 0;
        if(slot && e.Slot != piece.Equip || id && (!slot || e.Id != piece.Id) || race && e.GenderRace != piece.Race) return -1;
        return slot ? id ? race ? 0 : 1 : race ? 2 : 4 : race ? 3 : 5;
    }

    internal static bool IsOn(Dictionary<string, List<string>> options, MetaGroup group, MetaOption option) {
        foreach(var (name, on) in options)
            if(string.Equals(name, group.Name, StringComparison.OrdinalIgnoreCase)) return on.Contains(option.Name);
        return false;
    }

    /// <summary>The option switched: a Penumbra temporary setting on your collection, the rest of the mod as it is now.
    /// True: done (or Penumbra said no - told in chat).</summary>
    private bool SwitchPart(PartialOption part, string by) {
        try {
            var (valid, _, (collection, _)) = Interface.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
            if(!valid || Objects.LocalPlayer == null) {
                Say("[Slappy & Grabby] your character isn't there right now - nothing came off.");
                return true;
            }
            var (code, now) = Interface.GetIpcSubscriber<Guid, string, string, bool, bool, int, (int, (bool, int, Dictionary<string, List<string>>, bool, bool)?)>("Penumbra.GetCurrentModSettingsWithTemp")
                .InvokeFunc(collection, part.Mod, string.Empty, false, false, PartialKey);
            if(code != 0 || now is not { } current || !current.Item1) {
                Say("[Slappy & Grabby] that mod changed meanwhile - nothing came off.");
                Log.Warning($"[undress] partial: {part.ModName} settings unreadable or off (code {code})");
                return true;
            }
            // (set that way meanwhile - a design applied while asking: nothing to switch, nothing to put back)
            if((current.Item3.FirstOrDefault(g => string.Equals(g.Key, part.Group, StringComparison.OrdinalIgnoreCase)).Value?.Contains(part.Option) ?? false) == part.On) {
                Say($"[Slappy & Grabby] that part of your {UndressName(part.Slot)} is already off.");
                Log.Information($"[undress] partial: {part.ModName} / {part.Group} / {part.Option} already {(part.On ? "on" : "off")}");
                return true;
            }
            // whose setting the option goes into: none there - a new one of ours; ours, or Glamourer's - switched inside
            // it, the setting staying theirs (their key, their name); another plugin's (its key unknown) - left alone
            var (queried, held, holder) = QueryTemporary(collection, part.Mod);
            var owner = held == null ? PartialSource : holder;
            if(queried != 0 || !PartialOwners.TryGetValue(owner, out var key)) {
                Say("[Slappy & Grabby] another plugin is setting that mod right now - nothing came off.");
                Log.Warning($"[undress] partial: {part.ModName} has someone else's temporary setting ({holder}, code {queried}) - left alone");
                return true;
            }
            var inherit = held is { Inherit: true };   // (it inherited from the parent collections: back to that on redress)
            int result;
            try {
                result = ApplyOption(collection, part.Mod, part.GroupId, part.Group, part.OptionId, part.Option, part.On, false, key, owner);
            } catch(Dalamud.Plugin.Ipc.Exceptions.IpcError) {
                // (an older Penumbra: the whole mod's settings sent back by name - a group left out would go to its
                // default - with the one option switched; into a setting of ours only)
                if(owner != PartialSource || !part.NamesSafe) {
                    Say("[Slappy & Grabby] your Penumbra is too old to switch just that option of that mod - nothing came off.");
                    Log.Warning($"[undress] partial: no ApplyPreset, and {part.ModName} is {owner}'s or has options named twice that are on - left alone");
                    return true;
                }
                var options = new Dictionary<string, IReadOnlyList<string>>();
                var found = false;
                foreach(var (group, names) in current.Item3) {
                    var list = new List<string>(names);
                    if(string.Equals(group, part.Group, StringComparison.OrdinalIgnoreCase)) {
                        found = true;
                        if(part.Previous != null) list.Clear();   // (a Single group: just the one chosen)
                        list.Remove(part.Option);
                        if(part.On) list.Add(part.Option);
                    }
                    options[group] = list;
                }
                if(!found && part.On) options[part.Group] = new List<string> { part.Option };
                result = Interface.GetIpcSubscriber<int, string, string, (bool, bool, int, IReadOnlyDictionary<string, IReadOnlyList<string>>), string, int, int>("Penumbra.SetTemporaryModSettingsPlayer.V5")
                    .InvokeFunc(0, part.Mod, string.Empty, (false, true, current.Item2, options), PartialSource, PartialKey);
            }
            if(result != 0) {
                Say($"[Slappy & Grabby] Penumbra couldn't switch that mod option (code {result}) - nothing came off.");
                Log.Warning($"[undress] partial: Penumbra said {result} to {part.ModName} / {part.Group} / {part.Option}");
                return true;
            }
            // (Penumbra says yes even when it found no such group or option, leaving a copy of the settings as ours: read it back)
            var (_, after) = Interface.GetIpcSubscriber<Guid, string, string, bool, bool, int, (int, (bool, int, Dictionary<string, List<string>>, bool, bool)?)>("Penumbra.GetCurrentModSettingsWithTemp")
                .InvokeFunc(collection, part.Mod, string.Empty, false, false, PartialKey);
            var onNow = after?.Item3.FirstOrDefault(g => string.Equals(g.Key, part.Group, StringComparison.OrdinalIgnoreCase)).Value;
            // (on, too: an inherit setting with nothing to inherit reads as the collection's own, yet the mod is off)
            if(after is not { Item1: true, Item5: true } || (onNow?.Contains(part.Option) ?? false) != part.On) {
                if(held == null)
                    Interface.GetIpcSubscriber<Guid, string, string, int, int>("Penumbra.RemoveTemporaryModSettings.V5").InvokeFunc(collection, part.Mod, string.Empty, PartialKey);
                else if(inherit) Undo(collection, part.Mod, part.GroupId, part.Group, part.OptionId, part.Option, part.On, part.Previous, part.PreviousId, true, key, owner);   // (inheriting again)
                Say("[Slappy & Grabby] Penumbra didn't switch that mod option - nothing came off.");
                Log.Warning($"[undress] partial: {part.ModName} / {part.Group} / {part.Option} not {(part.On ? "on" : "off")} after the switch");
                return true;
            }
            // (the setting as we leave it: redress switches the option back only while it's still just that)
            partialSwitches.Add(new PartialSwitch(collection, part.Mod, part.ModName, part.GroupId, part.Group, part.OptionId, part.Option, part.On, part.Previous, part.PreviousId,
                owner, inherit, QueryTemporary(collection, part.Mod).Held));
            partialWatch = (part.Model, part.Attribute, part.File, part.Attributes, DateTime.UtcNow.AddSeconds(5));
            Count(ref config.StatUndressed);
            Say($"[Slappy & Grabby] part of your {UndressName(part.Slot)} came off ({by}) - /slappy redress puts everything back.");
            Log.Information($"[undress] partial: {part.ModName} / {part.Group} / {part.Option} {(part.On ? "on" : "off")}{(part.Previous != null ? $" (was {part.Previous})" : "")} ({by}, in {owner}'s setting)");
        } catch(Exception ex) {
            Say("[Slappy & Grabby] partial undressing needs Penumbra - it isn't there (or is too old).");
            Log.Warning($"[undress] partial: Penumbra: {ex}");
        }
        return true;
    }

    /// <summary>The options switched back (redress, unloading): ours go with our key; one in Glamourer's setting is
    /// switched back while that setting is still just as we left it (if Glamourer has set the mod since, its say
    /// stands). False: none were switched.</summary>
    private bool PutPartsBack() {
        if(partialSwitches.Count == 0) return false;
        var takenOver = new List<string>();
        foreach(var collection in partialSwitches.Select(s => s.Collection).Distinct().ToArray()) {
            var switches = partialSwitches.Where(s => s.Collection == collection).ToArray();
            // (the last switched first: each put back as it was before it)
            foreach(var s in switches.Reverse()) {
                try {
                    var (code, held, holder) = QueryTemporary(collection, s.Mod);
                    var step = PutBackStep(code, held, holder, s);
                    if(step == PutBack.Tell) takenOver.Add($"{s.ModName} ({holder})");
                    if(step != PutBack.SwitchBack) continue;
                    var back = Undo(collection, s.Mod, s.GroupId, s.Group, s.OptionId, s.Option, s.On, s.Previous, s.PreviousId, s.Inherit, PartialOwners[holder], holder);
                    if(back != 0) takenOver.Add($"{s.ModName} ({holder})");
                    Log.Information($"[undress] partial: {s.ModName} / {s.Group} / {s.Option} back in {holder}'s setting (Penumbra {back})");
                } catch(Exception ex) {
                    Log.Warning($"[undress] partial: {s.ModName} not put back: {ex}");
                }
            }
            try {
                // (only settings made with our key go; 1: none left - Penumbra drops them on a mod reload -, 2: collection gone)
                var result = Interface.GetIpcSubscriber<Guid, int, int>("Penumbra.RemoveAllTemporaryModSettings.V5").InvokeFunc(collection, PartialKey);
                if(result is 0 or 1 or 2) foreach(var s in switches) partialSwitches.Remove(s);
                Log.Information($"[undress] partial: mod options back (Penumbra {result})");
            } catch(Exception ex) {
                foreach(var s in switches) partialSwitches.Remove(s);   // (no Penumbra: its temporary settings went with it)
                Log.Warning($"[undress] partial: Penumbra: {ex}");
            }
        }
        if(takenOver.Count > 0) Say($"[Slappy & Grabby] another plugin took over {string.Join(", ", takenOver.Distinct())} - what came off there stays off until you set it back in Penumbra.");
        if(partialSwitches.Count == 0) partialWatch = null;
        return true;
    }

    /// <summary>Whether a mod's temporary setting is one an option can't be switched inside: Penumbra said no (a key
    /// above 0), its owner's key isn't known, or it's someone else's and Penumbra can't switch one option (no presets).</summary>
    internal static bool LeftAlone(int code, string holder, bool presets) =>
        code != 0 || !PartialOwners.ContainsKey(holder) || !presets && holder != PartialSource;

    /// <summary>What redress does with one switched option, from the mod's temporary setting now: switch it back when
    /// that setting is still just as we left it (ours aside: they go with our key); tell when it has changed since with
    /// the option still switched, or Penumbra hides it from us (a key above 0); else nothing - the setting's gone, the
    /// option's back, or it inherits now (what's stored isn't in effect).</summary>
    internal static PutBack PutBackStep(int code, TempSetting? held, string holder, PartialSwitch s) {
        if(code == 19) return PutBack.Tell;
        if(code != 0 || held is not { } now || holder == PartialSource || now.Inherit || !IsSwitched(now.Options, s)) return PutBack.Nothing;
        return holder == s.Source && PartialOwners.ContainsKey(holder) && s.After is { } after && SameSetting(now, after) ? PutBack.SwitchBack : PutBack.Tell;
    }

    /// <summary>Whether that option is still as we switched it, in a temporary setting's options.</summary>
    internal static bool IsSwitched(Dictionary<string, List<string>> options, PartialSwitch s) {
        foreach(var (group, on) in options)
            if(string.Equals(group, s.Group, StringComparison.OrdinalIgnoreCase)) return on.Contains(s.Option) == s.On;
        return !s.On;
    }

    internal static bool SameSetting(TempSetting a, TempSetting b) {
        if(a.Inherit != b.Inherit || a.Enabled != b.Enabled || a.Priority != b.Priority || a.Options.Count != b.Options.Count) return false;
        foreach(var (group, on) in a.Options)
            if(!b.Options.TryGetValue(group, out var other) || !on.ToHashSet().SetEquals(other)) return false;
        return true;
    }

    /// <summary>A mod's temporary setting in that collection: (Penumbra's code, its settings - null: none -, whose it is).</summary>
    private (int Code, TempSetting? Held, string Holder) QueryTemporary(Guid collection, string mod) {
        var (code, held, holder) = Interface.GetIpcSubscriber<Guid, string, string, int, (int, TempSetting?, string)>("Penumbra.QueryTemporaryModSettings.V5")
            .InvokeFunc(collection, mod, string.Empty, PartialKey);
        return (code, held, holder ?? string.Empty);
    }

    private Dalamud.Plugin.Ipc.ICallGateSubscriber<Guid, (string, string), (Dictionary<(Guid, string?), (Dictionary<(Guid, string?), byte>, bool)>, int, short, bool, byte), int, int, string, int> ApplyPresetIpc =>
        Interface.GetIpcSubscriber<Guid, (string, string), (Dictionary<(Guid, string?), (Dictionary<(Guid, string?), byte>, bool)>, int, short, bool, byte), int, int, string, int>("Penumbra.ApplyPreset");

    /// <summary>A switch taken back: a Single group's choice before chosen again, or the option switched the other way.</summary>
    private int Undo(Guid collection, string mod, Guid groupId, string group, Guid optionId, string option, bool on, string? previous, Guid previousId, bool inherit, int key, string source) =>
        previous != null
            ? ApplyOption(collection, mod, groupId, group, previousId, previous, true, inherit, key, source)
            : ApplyOption(collection, mod, groupId, group, optionId, option, !on, inherit, key, source);

    /// <summary>One option of a mod switched (on / off) in that collection's temporary setting with that key and name,
    /// the rest of the mod as it is (Penumbra's presets: option state 3 on, 2 off; the mod's state 0 kept, 1 inheriting
    /// from the parent collections again). Penumbra's code.</summary>
    private int ApplyOption(Guid collection, string mod, Guid groupId, string group, Guid optionId, string option, bool on, bool inherit, int key, string source) {
        var preset = (new Dictionary<(Guid, string?), (Dictionary<(Guid, string?), byte>, bool)> {
            [(groupId, group)] = (new Dictionary<(Guid, string?), byte> { [(optionId, option)] = on ? (byte)3 : (byte)2 }, false),
        }, 0, (short)1, false, inherit ? (byte)1 : (byte)0);
        return ApplyPresetIpc.InvokeFunc(collection, (mod, string.Empty), preset, 0, key, source);
    }

    /// <summary>Whether that attribute is off on that gear model now (null: the model there isn't that file any more).</summary>
    internal static unsafe bool? PieceHidden(nint actor, int modelSlot, string file, string[] attributes, string attribute) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        var characterBase = (CharacterBase*)draw;
        if(modelSlot >= characterBase->SlotCount) return null;
        var model = characterBase->Models[modelSlot];
        if(model == null || model->ModelResourceHandle == null) return null;
        var name = ResourcePath(ref model->ModelResourceHandle->ResourceHandle.FileName);
        var bar = name.LastIndexOf('|');
        if(bar >= 0) name = name[(bar + 1)..];
        var index = Array.IndexOf(attributes, attribute);
        if(name != file || index < 0 || index >= 32) return null;
        return (model->EnabledAttributeIndexMask & (1u << index)) == 0;
    }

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
