using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using static GrabbySlappy.ModMeta;
using static GrabbySlappy.ModOptions;
// (a mod's temporary setting as Penumbra reports it: Inherit - following the parent collections' settings -, the rest stored)
using TempSetting = (bool Inherit, bool Enabled, int Priority, System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> Options);

namespace GrabbySlappy;

/// <summary>In-flight background lookup state searching for a Penumbra option that hides the gear piece under a hand.</summary>
internal sealed class PartialLookup {
    public DateTime AskedAt, StartedAt = DateTime.UtcNow;
    public int Slot;                               // (the slot asked for: what comes off when no part is found)
    public HandHold? Hold;                         // (your own key, pressed while your skin was being read: begun with this hand once it's there)
    public SkinDraw? Draw;
    public Guid Collection;
    public bool Changed;
    public volatile bool Done;
    public bool GaveUp;                            // (took too long: the ask went on as a whole-slot one)
    public PartialOption? Found;
    public bool Agreed;                            // (a pair's ask agreed to before it came: goes ahead once looked up)
}

/// <summary>A mod option that hides the piece under the hand: switched on (or off) as a temporary setting.</summary>
/// Previous: a Single group's choice before (null: a Multi / IMC option switched on or off).
internal sealed record PartialOption(int Slot, int Model, string Mod, string ModName, string Group, Guid GroupId, string Option, Guid OptionId, bool On, bool NamesSafe,
    string Attribute, string File, string[] Attributes, string? Previous, Guid PreviousId, PartialPiece Piece);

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
internal sealed class PartialUndressing(Settings config, Undressing undressing, Consents consents, StatCounts statCounts) {
    // the character's gear models (0 head ... 4 feet): Penumbra's slot name, Glamourer's slot, the IMC attribute letter
    private static readonly (string Equip, int Slot, char Letter)[] GearModels = { ("Head", 3, 'm'), ("Body", 4, 't'), ("Hands", 5, 'g'), ("Legs", 7, 'd'), ("Feet", 8, 's') };

    private readonly Dictionary<string, PartialLookup> partialLookups = new();   // pairs' asks: by their sync code
    private PartialLookup? partialSelf;                                           // your own undress key
    private readonly List<PartialSwitch> partialSwitches = new();
    private (int Model, string Attribute, string File, string[] Attributes, DateTime Until)? partialWatch;   // (logs whether the piece went)

    /// <summary>The piece under your own hand is still being looked up.</summary>
    internal bool Looking => partialSelf is { Done: false };
    internal bool AnyOff => partialSwitches.Count != 0;
    /// <summary>Nothing looked up comes off later.</summary>
    internal void Forget() {
        partialSelf = null;
        partialLookups.Clear();
    }

    /// <summary>Every frame: your own undress key's lookup done - that part off, or the whole slot; and the log line
    /// saying whether the piece really went.</summary>
    internal void UpdatePartialUndress() {
        if(partialSelf is { } stale && (DateTime.UtcNow - stale.StartedAt).TotalSeconds > 15) partialSelf = null;   // (not handled in time: the plugin was off)
        if(partialSelf is { Hold: { } hand } early && !SpotWaits(hand, early.StartedAt)) {
            partialSelf = StartPartial(early.Slot, hand);
            if(partialSelf == null) undressing.TakeOff(early.Slot, "you");
        }
        if(partialSelf is { } mine && (mine.Done || (DateTime.UtcNow - mine.StartedAt).TotalSeconds > 10)) {
            partialSelf = null;
            if(!FinishPartial(mine, "you")) undressing.TakeOff(mine.Slot, "you");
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

    /// <summary>Your own undress key: the lookup begun, or waiting for your skin. False: none - the whole slot.</summary>
    internal bool Start(int slot, HandHold hold) {
        partialSelf = config.PartialUndress && UndressSlotKnown(slot) && SpotWaits(hold, DateTime.UtcNow) ? new() { Slot = slot, Hold = hold } : StartPartial(slot, hold);
        return partialSelf != null;
    }

    /// <summary>Where the hand is can't be told yet, your skin is being read again: a moment, three seconds at most.</summary>
    private static bool SpotWaits(HandHold? hold, DateTime askedAt) {
        if(hold == null || (DateTime.UtcNow - askedAt).TotalSeconds >= 3 || Objects.LocalPlayer is not { } self) return false;
        if(hold.Spot.ClickedVertex < 0 ? hold.Spot.ClickedRest == null : Skin(self.Address) != null) return false;
        RequestSkin(self.Address);
        return true;
    }

    /// <summary>The point of your skin under the hand. A hold keeps the reading it was clicked on: read again since, it's the nearest
    /// point there is now. Null: no spot clicked.</summary>
    private static SkinVertex? PointUnder(HandHold? hold, SkinCloud skin) {
        if(hold is not { Spot.ClickedCloud: { } clicked } || (uint)hold.Spot.ClickedVertex >= (uint)clicked.Vertices.Count) return null;
        var point = clicked.Vertices[hold.Spot.ClickedVertex];
        if(clicked == skin) return point;
        return Arms.SkinNearest(skin, point.Rest, point.RestNormal) is >= 0 and var now ? skin.Vertices[now] : null;
    }

    /// <summary>(A pair's ask:) still looking up which piece their hand is on - started the first time it's seen.</summary>
    internal bool Waiting(RemotePlayer remote, nint self) {
        if(!config.PartialUndress || !UndressSlotKnown(remote.Undress.UndressWanted)) return false;
        if(!partialLookups.TryGetValue(remote.Uid, out var lookup) || lookup.AskedAt != remote.Undress.UndressAskedAt) {
            // their hand on you placed last - the one their ask is for; no spot clicked with it: the whole slot
            HandHold? hold = null;
            foreach(var h in remote.Hands)
                if(h is { Releasing: false } && h.Actor == self && (hold == null || h.PlacedAt > hold.PlacedAt)) hold = h;
            if(SpotWaits(hold, remote.Undress.UndressAskedAt)) return true;
            lookup = StartPartial(remote.Undress.UndressWanted, hold) ?? new PartialLookup { Done = true };
            lookup.AskedAt = remote.Undress.UndressAskedAt;
            lookup.Agreed = consents.UndressAgreed(remote.Uid, consume: false);
            partialLookups[remote.Uid] = lookup;
        }
        if(lookup.Done || lookup.GaveUp) return false;
        lookup.GaveUp = (DateTime.UtcNow - lookup.StartedAt).TotalSeconds > 10;
        return !lookup.GaveUp;
    }

    /// <summary>(A pair's ask:) agreed to before it came and being looked up: their hand leaving meanwhile doesn't call it
    /// off (without partial undressing it would have gone ahead at once).</summary>
    internal bool Agreed(RemotePlayer remote) =>
        config.PartialUndress && partialLookups.TryGetValue(remote.Uid, out var lookup) && lookup.AskedAt == remote.Undress.UndressAskedAt && lookup.Agreed;

    /// <summary>(A pair's ask:) the part found for it - null: none, the whole slot.</summary>
    internal PartialOption? Found(RemotePlayer remote) =>
        config.PartialUndress && partialLookups.TryGetValue(remote.Uid, out var lookup) && lookup.AskedAt == remote.Undress.UndressAskedAt && lookup.Done && !lookup.GaveUp ? lookup.Found : null;

    /// <summary>(A pair's ask, agreed to:) the part found for it off. False: none found - the whole slot it is.</summary>
    internal bool TakeOff(RemotePlayer remote, string by) =>
        config.PartialUndress && partialLookups.TryGetValue(remote.Uid, out var lookup) && lookup.AskedAt == remote.Undress.UndressAskedAt &&
        partialLookups.Remove(remote.Uid) && FinishPartial(lookup, by);

    // A redraw while finding the piece or asking about it doesn't give leave to take the new clothes off.
    private bool FinishPartial(PartialLookup lookup, string by) {
        if(lookup.Draw is not { } draw) return false;
        var done = lookup.Done;
        if(done && lookup.Changed) draw.Look.Invalidate();
        if(Objects.LocalPlayer?.Address != draw.Actor || !draw.Current()) return OutfitChanged();
        if(!done || lookup.GaveUp || lookup.Found is not { } part) return false;
        if(GearAt(draw, part.Model, part.Piece.Race) != part.Piece) return OutfitChanged();
        return SwitchPart(part, by, draw, lookup.Collection);
    }

    private bool OutfitChanged() {
        Say("[Slappy & Grabby] your outfit changed meanwhile - nothing came off.");
        return true;
    }

    private static bool PartialCollection(SkinDraw draw, Guid collection) {
        if(collection == Guid.Empty || draw.Index != 0 || Objects.LocalPlayer?.Address != draw.Actor) return false;
        var (valid, _, (assigned, _)) = Interface.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
        // A temporary collection can be drawing you instead of the one assigned to you.
        if(draw.Collection() is not { Enabled: true } current || current.Id == Guid.Empty) return false;
        if(current.Id != collection) { draw.Look.Invalidate(); return false; }
        return valid && assigned == collection;
    }

    // The character's own gear record keeps the real gear under a glamour.
    private static unsafe PartialPiece GearAt(SkinDraw draw, int model, int race) {
        var body = (CharacterBase*)draw.Draw;
        var worn = body->GetModelType() == CharacterBase.ModelType.Human
            ? (&((Human*)body)->Head)[model] : ((GameCharacter*)draw.Actor)->DrawData.Equipment((DrawDataContainer.EquipmentSlot)model);
        return new(GearModels[model].Equip, worn.Id, worn.Variant, race);
    }

    /// <summary>Starts looking up the piece the hand is on and a mod option hiding just it. Null: not looked up
    /// (partial undressing off, no spot clicked, Penumbra not there).</summary>
    private unsafe PartialLookup? StartPartial(int slot, HandHold? hold) {
        if(!config.PartialUndress || !UndressSlotKnown(slot) || Objects.LocalPlayer is not { } self) return null;
        if(Skin(self.Address) is not { Draw: { } look, Outfit: { } outfit, Input: { } input } cloud || PointUnder(hold, cloud) is not { } spot ||
            spot.RestNormal.LengthSquared() < 1e-6f) return null;
        try {
            var body = ((GameCharacter*)self.Address)->GameObject.DrawObject;
            if(body == null || body->Object.GetObjectType() != ObjectType.CharacterBase) return null;
            var draw = new SkinDraw(self.Address, cloud.Number, self.ObjectIndex, (nint)body, look);
            var collection = cloud.Collection.Id;
            if(!PartialCollection(draw, collection)) return null;
            var gear = new PartialPiece[GearModels.Length];
            for(var i = 0; i < gear.Length && i < ((CharacterBase*)body)->SlotCount; i++) gear[i] = GearAt(draw, i, outfit.Race);
            // Penumbra: your collection, every mod's settings as they are now (temporary ones too), where the mods are
            var (code, settings) = Interface.GetIpcSubscriber<Guid, bool, bool, int, (int, Dictionary<string, (bool, int, Dictionary<string, List<string>>, bool, bool)>?)>("Penumbra.GetAllModSettings")
                .InvokeFunc(collection, false, false, PartialKey);
            var root = Interface.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();
            if(code != 0 || settings == null || string.IsNullOrEmpty(root)) {
                Log.Warning($"[undress] partial: Penumbra's mod settings couldn't be read (code {code})");
                return null;
            }
            var lookup = new PartialLookup { Slot = slot, Draw = draw, Collection = collection };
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
            var (at, facing, revision) = (spot.Rest, Vector3.Normalize(spot.RestNormal), look.Version.Files);
            Background.Run("undressing looked up", stopping => {   // (what's found is taken off by a later frame: nothing to finish once there are none)
                try {
                    var files = FilesOf(input);
                    if(look.Changed || files.Revision != revision) { lookup.Changed = true; return; }
                    var part = FindPartial(outfit, gear, at, facing, settings, root, locked, why, stopping);
                    lookup.Changed = look.Changed || !files.Still();
                    if(!lookup.Changed) lookup.Found = part;
                } catch(Exception ex) { Log.Warning($"[undress] partial: the lookup failed ({ex})"); }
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
    private PartialOption? FindPartial(Ape.Outfit outfit, PartialPiece[] gear, Vector3 at, Vector3 facing,
        Dictionary<string, (bool Enabled, int Priority, Dictionary<string, List<string>> Options, bool Inherited, bool Temporary)> settings, string root, HashSet<string> locked,
        string why, CancellationToken stopping) {
        if(FindPiece(outfit, at, facing) is not var (hit, parts) || hit.Model is not { } mdl) {
            Log.Information("[undress] partial: no gear under the hand - the whole slot");
            return null;
        }
        var piece = gear[hit.Slot];
        var (_, slot, letter) = GearModels[hit.Slot];
        var switchable = Switchable(mdl, parts, letter);
        var where = $"{Path.GetFileName(hit.Input.File)} {(switchable.Count > 0 ? string.Join("+", switchable) : "main piece")}";
        if(switchable.Count == 0) { Log.Information($"[undress] partial: hand on {where} - the whole slot"); return null; }
        var mods = new Dictionary<string, (ModMeta Meta, int Priority, Dictionary<string, List<string>> Options, bool Temporary)>();
        var unread = new List<string>();
        foreach(var (dir, s) in settings) {
            if(stopping.IsCancellationRequested) return null;
            if(!s.Enabled) continue;
            if(ReadModMeta(Path.Combine(root, dir)) is { } meta) mods[dir] = (meta, s.Priority, s.Options, s.Temporary);
            else unread.Add(dir);
        }
        var vanilla = VanillaImc(piece.Equip, piece.Id, piece.Variant);
        var model = WeighModel(mdl, parts, hit.Input.Attributes, letter);
        if(PickOption(mods, piece, switchable, locked, vanilla, model) is not { } pick) {
            Log.Information($"[undress] partial: hand on {where} - no mod option hides it, the whole slot");
            Log.Information($"[undress] partial: why: {ExplainMiss(mods, piece, switchable, locked, vanilla)} | mods root '{root}', on but unreadable: {string.Join(", ", unread)} | {why}");
            return null;
        }
        Log.Information($"[undress] partial: hand on {where} - {pick.ModName} / {pick.Group} / {pick.Option} {(pick.On ? "on" : "off")}{(pick.Previous != null ? $" (was {pick.Previous})" : "")} hides {pick.Attribute}" +
            $" ({(pick.Cost >= PieceCost ? $"{pick.Cost / PieceCost} other piece(s) with it" : "nothing else")})");
        return new PartialOption(slot, hit.Slot, pick.Mod, pick.ModName, pick.Group, pick.GroupId, pick.Option, pick.OptionId, pick.On, pick.NamesSafe, pick.Attribute, hit.Input.File,
            model.Names, pick.Previous, pick.PreviousId, piece);
    }

    /// <summary>The game's own IMC attributes for the item (what's drawn when no mod has a say), null: unknown.</summary>
    private ushort? VanillaImc(string equip, int id, int variant) {
        try {
            return ImcMask(Data.GetFile($"chara/equipment/e{id:D4}/e{id:D4}.imc")?.Data, Array.FindIndex(GearModels, g => g.Equip == equip), variant);
        } catch(Exception) {
            return null;
        }
    }

    /// <summary>Which piece: every shown cloth vertex of every gear model in front of the skin point (-6..15 cm along its
    /// facing, within 2.5 cm of that line, facing the same way), rest pose; the one furthest out is what the hand is on.
    /// Its slot and its piece (submesh attributes).</summary>
    private static (Ape.BoundSlot Gear, uint Parts)? FindPiece(Ape.Outfit outfit, Vector3 at, Vector3 facing) {
        var bestT = float.MinValue;
        (Ape.BoundSlot, uint)? best = null;
        foreach(var gear in outfit.Slots.Span) {
            if((uint)gear.Slot >= GearModels.Length) continue;
            foreach(var mesh in gear.Meshes.Span) {
                if(mesh.Drawn.Hidden || IsBodySkinMaterial(mesh.Source.Material)) continue;
                var vertices = mesh.Vertices.Span;
                for(var i = 0; i < vertices.Length; i++) {
                    var vertex = vertices[i];
                    if(vertex.Count == 0) continue;
                    var d = vertex.Rest - at;
                    var t = Vector3.Dot(d, facing);
                    if(t < -0.06f || t > 0.15f || t <= bestT) continue;
                    if(d.LengthSquared() - t * t > 0.025f * 0.025f) continue;
                    var normal = vertex.Normal;
                    if(normal.LengthSquared() > 1e-6f && Vector3.Dot(normal, facing) < 0) continue;
                    bestT = t;
                    var first = mesh.Drawn.FirstPart.Span[i];
                    best = (gear, first < 0 ? 0u : mesh.Source.Parts.Span[first].Attributes);
                }
            }
        }
        return best;
    }

    /// <summary>The option switched: a Penumbra temporary setting on your collection, the rest of the mod as it is now.
    /// True: done (or Penumbra said no - told in chat).</summary>
    private bool SwitchPart(PartialOption part, string by, SkinDraw draw, Guid collection) {
        try {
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
            if(queried != 0 || !TryPartialKey(owner, out var key)) {
                Say("[Slappy & Grabby] another plugin is setting that mod right now - nothing came off.");
                Log.Warning($"[undress] partial: {part.ModName} has someone else's temporary setting ({holder}, code {queried}) - left alone");
                return true;
            }
            var inherit = held is { Inherit: true };   // (it inherited from the parent collections: back to that on redress)
            int result;
            if(!PartialCollection(draw, collection)) return OutfitChanged();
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
                if(!PartialCollection(draw, collection)) return OutfitChanged();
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
            statCounts.Count(ref config.StatUndressed);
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
    internal bool PutPartsBack() {
        if(partialSwitches.Count == 0) return false;
        var takenOver = new List<string>();
        foreach(var collection in partialSwitches.Select(s => s.Collection).Distinct().ToArray()) {
            var switches = partialSwitches.Where(s => s.Collection == collection).ToArray();
            // (the last switched first: each put back as it was before it)
            foreach(var s in switches.Reverse()) {
                try {
                    var (code, held, holder) = QueryTemporary(collection, s.Mod);
                    var step = PutBackStep(code, held, holder, s, out var key);
                    if(step == PutBack.Tell) takenOver.Add($"{s.ModName} ({holder})");
                    if(step != PutBack.SwitchBack) continue;
                    var back = Undo(collection, s.Mod, s.GroupId, s.Group, s.OptionId, s.Option, s.On, s.Previous, s.PreviousId, s.Inherit, key, holder);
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
    private static unsafe bool? PieceHidden(nint actor, int modelSlot, string file, string[] attributes, string attribute) {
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
}
