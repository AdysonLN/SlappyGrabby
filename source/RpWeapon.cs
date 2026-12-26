using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace GrabbySlappy;

// Everything of ours that's seen in the world - the props, the phone and its stick, toys, leashes, the liquids - as the game's own loose weapons: the ones that stand about as scenery: a model in the world with no character to it, so none of
// the few character slots is taken. Its bones are ours to move, as a stand-in's (LeashActor.cs): that's what's fallen back on where this can't be.
// A model that's nobody's gets the files of Penumbra's default collection: so ours go to every collection, on weapons nothing in the
// game uses. What poses them knows each by a body of its own (LooseBody): laid out as a character is, with nothing in it but where it is and
// its model - ours, in none of the game's lists, never a character. Made and taken away as the game does with its own (CreatePrimary, DestroyPrimary): only in its own tick, on its main thread.
public sealed partial class Plugin {
    // (no item's, no NPC's, in no zone's scenery; one material, no animation or physics of their own. Lent to one look after another: whose
    // files a model has is settled as it's loaded, so a weapon's only taken for that long)
    private static readonly ushort[] LooseWeapons = { 1964, 1965, 1966, 1968, 1970, 1972, 1975, 1976, 1960, 1961, 1951, 1948, 1945, 1933, 1925, 1921, 1919, 1916, 1914, 1910, 1907, 1799, 1707, 509, 619, 690, 693, 1301, 5461, 5521, 551, 1908, 1917, 1918, 1944 };
    private const string LooseTag = "SlappyProps", LooseSkinTag = "SlappyPropSkins";
    private const byte LooseLoaded = 3, LooseFailed = 4;         // (as the game asks it: IsPrimaryLoaded)

    /// <summary>A weapon lent to a look: its files are that look's.</summary>
    internal sealed class LooseSlot { public required ushort Weapon; public string Look = string.Empty, Model = string.Empty, File = string.Empty, Material = string.Empty; public double UsedAt, FiledAt; public int Loading; }

    internal sealed class LooseModel {
        public required string Look;
        public nint Model;
        public LooseSlot? Slot;                                  // (while it loads)
        public string File = string.Empty, Material = string.Empty;   // (what it's to come as)
        public double MadeAt;
    }
    internal sealed class Loose {
        public string Look = string.Empty;                       // (wanted now)
        public double WantedAt;
        public nint Body;                                        // (what it's known by to what poses it - the RP props have none)
        public int WantedIn;                                     // (...in which frame last)
        public LooseModel? Now, Next;                            // (Next: another look's, on its way - what there is stays till it's there)
        public LooseModel? Before;                               // (a prop's: the one Now's just taken over from, seen till that's been drawn)
        public int BeforeTill;
    }

    private readonly LooseSlot[] looseSlots = LooseWeapons.Select(w => new LooseSlot { Weapon = w }).ToArray();
    private readonly Dictionary<(nint Owner, nint Slot), Loose> loose = new();
    private readonly Dictionary<string, double> looseBad = new();   // (a look that didn't come out: not tried again till then)
    private readonly object looseLock = new();
    private bool looseTextures, looseWorks, looseAgain;
    private double looseTriedAt = -99, looseAddedAt;
    private readonly RetiredModels looseRetired = new(InTheWorld, m => LooseState(m) is LooseLoaded or LooseFailed, LooseHidden, LooseDestroyed);   // (let go of, not destroyed yet)
    private uint looseIn;
    private int looseMade;

    /// <summary>(The UI, every frame) that look wanted for them: a loose weapon, or a stand-in where that can't be.</summary>
    private void WantRpModel(nint owner, nint slot, string look) {
        if(config.RpLoose && !config.LeashVanillaTest && LooseWant(owner, slot, look)) return;
        WantStandIn(owner, slot, look);
    }

    /// <summary>That look wanted for them. False: a stand-in's to be there instead, or still.</summary>
    private bool LooseWant(nint owner, nint slot, string look) {
        var now = clock.Elapsed.TotalSeconds;
        bool there, can;
        lock(looseLock) {
            can = LooseMay(now) && !(looseBad.TryGetValue(look, out var till) && now < till);
            if(!loose.TryGetValue((owner, slot), out var one)) { if(can) loose[(owner, slot)] = one = new Loose { Body = RpSlot(slot) ? 0 : LooseBody() }; }
            there = one?.Now != null;
            if(one != null && (can || there)) (one.Look, one.WantedAt, one.WantedIn) = (can ? look : one.Now!.Look, now, renderFrame);
        }
        // (a stand-in that's there already stays till the other is)
        return there || can && StandInOf(owner, slot) == 0;
    }

    /// <summary>Penumbra gives our files, or it's to be tried (again).</summary>
    private bool LooseMay(double now) => looseWorks || now - looseTriedAt > 10 || looseTriedAt < 0;

    /// <summary>...asked afresh whether it does: at once, or a while after then.</summary>
    private void LooseDoubt(double triedAt) => (looseWorks, looseTriedAt) = (false, triedAt);

    /// <summary>(Bone update) this one needs something of its own - a leash, a phone, a toy, a liquid.</summary>
    private void WantLeashActor(nint holder, nint leashed, string look) => WantRpModel(holder, leashed, look);

    /// <summary>What that's posed by, once it's there: a loose weapon's body, or its stand-in. 0: nothing yet.</summary>
    private nint LeashActorOf(nint holder, nint leashed) {
        if(LooseOf(holder, leashed) is { } one) return LooseIsIt(one) ? one.Body : 0;
        return StandInOf(holder, leashed);
    }

    /// <summary>The loose weapon that's there for them. Null: none yet.</summary>
    private Loose? LooseOf(nint owner, nint slot) { lock(looseLock) return loose.TryGetValue((owner, slot), out var one) && one.Now != null ? one : null; }

    /// <summary>...and it's what's wanted, not still what was there before.</summary>
    internal static bool LooseIsIt(Loose one) => TypePart(one.Now!.Look) == TypePart(one.Look);

    // (never given back while the plugin runs: one that's remembered somewhere a frame too long is still only an empty body)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, bool> looseBodies = new();
    private static readonly Queue<nint> looseSpare = new();

    internal static bool IsLooseBody(nint actor) => actor != 0 && looseBodies.ContainsKey(actor);

    /// <summary>(Held: looseLock) one not used for the longest while, or a new one.</summary>
    internal static unsafe nint LooseBody() {
        const int Size = 0x4000;                                 // (more than any character there is)
        if(looseSpare.Count > 16) return looseSpare.Dequeue();
        var body = (nint)System.Runtime.InteropServices.NativeMemory.AllocZeroed(Size);
        ((GameObjectStruct*)body)->ObjectIndex = ushort.MaxValue;
        looseBodies[body] = true;
        return body;
    }

    /// <summary>What it's drawn with from now on.</summary>
    private unsafe void LooseIs(Loose one, LooseModel? now) {
        lock(looseLock) {
            one.Now = now;
            if(one.Body != 0) ((GameObjectStruct*)one.Body)->DrawObject = (DrawObject*)(now?.Model ?? 0);
        }
    }

    /// <summary>Its body let go of: another's, in a while.</summary>
    private void LooseLeaves(Loose one) {
        LooseIs(one, null);
        lock(looseLock) { if(one.Body != 0) { looseSpare.Enqueue(one.Body); Presence.LetGo(one.Body); } one.Body = 0; }
    }

    /// <summary>(Unloading, the bone update off) the bodies freed.</summary>
    internal static unsafe void LooseBodiesGone() {
        looseSpare.Clear();
        foreach(var body in looseBodies.Keys.ToArray()) { looseBodies.TryRemove(body, out _); System.Runtime.InteropServices.NativeMemory.Free((void*)body); }
    }

    /// <summary>What a prop's drawn with now: the loose weapon, or its stand-in's model. 0: nothing yet.</summary>
    private unsafe nint RpModelOf(nint owner, nint slot) {
        if(LooseOf(owner, slot) is { } one) return LooseIsIt(one) ? one.Now!.Model : 0;
        var actor = StandInOf(owner, slot);
        return actor == 0 ? 0 : (nint)((GameObjectStruct*)actor)->DrawObject;
    }

    /// <summary>The one that's just been taken over from, a frame or two more. 0: none.</summary>
    private nint RpModelBefore(nint owner, nint slot) { lock(looseLock) return loose.TryGetValue((owner, slot), out var one) && one.Before is { } before ? before.Model : 0; }

    private void LooseBeforeAway(Loose one) {
        LooseModel? before;
        lock(looseLock) (before, one.Before) = (one.Before, null);
        LooseAway(before);
    }

    private bool RpIsLoose(nint owner, nint slot) => LooseOf(owner, slot) != null;

    /// <summary>How many props there's room for: a stand-in's one of the few characters there can be.</summary>
    private int RpRoomFor() => looseWorks && config.RpLoose ? 200 : rpModelsNow;

    internal static Dictionary<string, string> LooseFiles(Dictionary<string, string> files, ushort weapon) {
        var root = $"chara/weapon/w{weapon:0000}/";
        var to = new Dictionary<string, string>();
        foreach(var (game, file) in files) {
            var name = game[(game.LastIndexOf('/') + 1)..];
            if(game == LeashModelPath) to[LooseModelPath(weapon)] = file;
            else if(game == LeashSkeletonPath) to[$"{root}skeleton/base/b0001/skl_w{weapon:0000}b0001.sklb"] = file;
            else if(name.EndsWith(".mtrl", StringComparison.Ordinal)) to[$"{root}obj/body/b0001/material/v0001/{name}"] = file;
        }
        return to;
    }
    internal static string LooseModelPath(ushort weapon) => $"chara/weapon/w{weapon:0000}/obj/body/b0001/model/w{weapon:0000}b0001.mdl";

    /// <summary>Every prop's pictures, by the names their materials have for them: no two props' are the same, and nothing else has them.</summary>
    internal static Dictionary<string, string> LoosePictures(string folder, IReadOnlyDictionary<string, SlappyProps.PropRig> rigs) {
        var to = new Dictionary<string, string>();
        foreach(var (type, rig) in rigs)
            foreach(var (game, file) in rig.Paths) {
                if(!game.EndsWith(".tex", StringComparison.Ordinal) || !game[(game.LastIndexOf('/') + 1)..].StartsWith("rp_", StringComparison.Ordinal)) continue;
                to[game] = Path.GetFullPath(Path.Combine(folder, "assets", type, file));
                // (the same with a drink that can't be seen through, for the glasses that have one: SlappyProps.PropFiles)
                if(rig.Strips != 0 && file == $"rp_{type}_n.tex" && Path.GetFullPath(Path.Combine(folder, "assets", type, $"rp_{type}_c_n.tex")) is var thick && File.Exists(thick)) to[game.Replace($"rp_{type}_n.tex", $"rp_{type}_k.tex")] = thick;
            }
        return to;
    }

    // ---- the phone, toys, leashes, liquids: the same files their stand-ins get. Those have pictures the real Wind-Up Leviathan has too: given to
    // every collection it'd be drawn with them - so ours go by another name (as long, put in the material in its place)
    private const string LooseName = "/slp_m8146b0001_", LooseNamed = "/v01_m8146b0001_";
    private readonly Dictionary<string, string> looseSkinPictures = new();
    private bool looseSkinsIn, looseOldGone;

    /// <summary>A material's pictures by the names they have here.</summary>
    internal static byte[] LooseRenamed(byte[] material) {
        byte[] from = System.Text.Encoding.ASCII.GetBytes(LooseNamed), to = System.Text.Encoding.ASCII.GetBytes(LooseName);
        var made = (byte[])material.Clone();
        for(var at = made.AsSpan().IndexOf(from); at >= 0; ) {
            to.CopyTo(made, at);
            var next = made.AsSpan(at + to.Length).IndexOf(from);
            at = next < 0 ? -1 : at + to.Length + next;
        }
        return made;
    }

    private AskedAhead<LookFiles>? looseFiles;
    /// <summary>A look's files for a loose weapon. Pictures: every prop's, if they haven't been given yet. Ms: how long that took.</summary>
    internal sealed record LookFiles(Dictionary<string, string> Paths, Dictionary<string, string>? Pictures, double Ms);

    /// <summary>A look's files, written off the game's thread. Null: not yet.</summary>
    private LookFiles? LooseFilesOf(string look, double now, nint owner = 0) => (looseFiles ??= new(filesAhead)).Take(look, now, () => {
        // (one of the new looks they can have at once, from here: someone going through colours had a file written for every one of them)
        if(owner != 0 && !RpType(TypePart(look))) TakeLook(owner, look);
        // (its colours by the settings, as they are now: made here)
        var prop = RpType(TypePart(look));
        var pictures = prop && !looseTextures;
        var bytes = prop || SkinPart(look) == LeashSkinClassic ? null : SkinMaterialBytes(look);
        return () => {
            var from = System.Diagnostics.Stopwatch.GetTimestamp();
            var paths = LoosePaths(look, bytes);
            return new(paths, pictures && rpRigs is { } rigs ? LoosePictures(rpFolder, rigs) : null, System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
        };
    });

    /// <summary>(Off the game's thread) a look's files, for a loose weapon - its material (none: the leash's own) written out.</summary>
    private Dictionary<string, string> LoosePaths(string look, byte[]? skin) {
        if(RpType(TypePart(look))) return RpPaths(look) ?? throw new InvalidOperationException($"no such prop: {look}");
        var folder = Path.Combine(Interface.GetPluginConfigDirectory(), "leash", "loose");
        Directory.CreateDirectory(folder);
        if(!looseOldGone) {
            looseOldGone = true;
            WrittenFiles.OldGone(folder, "loose_*.mtrl");
        }
        var bytes = LooseRenamed(skin ?? File.ReadAllBytes(leashPaths[LeashMaterialPath]));
        var material = Path.Combine(folder, $"loose_{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16].ToLowerInvariant()}.mtrl");
        WrittenFiles.Put(material, bytes);
        var paths = PathsFor(look, material);
        paths[LeashMaterialPath] = material;
        return paths;
    }

    /// <summary>A look's pictures noted, by the names they have for us.</summary>
    private void LooseNote(Dictionary<string, string> paths) {
        foreach(var (game, file) in paths) {
            if(!game.EndsWith(".tex", StringComparison.Ordinal) || !game.Contains(LooseNamed, StringComparison.Ordinal)) continue;
            var ours = game.Replace(LooseNamed, LooseName);
            if(looseSkinPictures.TryGetValue(ours, out var had) && had == file) continue;
            looseSkinPictures[ours] = file;
            looseSkinsIn = false;
        }
    }

    /// <summary>Our pictures given to every collection, any that aren't yet.</summary>
    private bool LoosePicturesIn(string look, Dictionary<string, string>? pictures = null) {
        if(RpType(TypePart(look))) {
            if(!looseTextures && rpRigs is { } rigs) looseTextures = PenumbraFunc<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5", LooseTag, pictures ?? LoosePictures(rpFolder, rigs), string.Empty, 99) == 0;
            return looseTextures;
        }
        if(!looseSkinsIn) looseSkinsIn = PenumbraFunc<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5", LooseSkinTag, new Dictionary<string, string>(looseSkinPictures), string.Empty, 99) == 0;
        return looseSkinsIn;
    }

    /// <summary>A weapon for that look: the one that has it, else the one unused the longest - none that's being loaded from.</summary>
    internal static LooseSlot? LooseSlotFor(LooseSlot[] slots, string look) {
        LooseSlot? oldest = null;
        foreach(var slot in slots) {
            if(slot.Look == look) return slot;
            if(slot.Loading == 0 && (oldest == null || slot.UsedAt < oldest.UsedAt)) oldest = slot;
        }
        return oldest;
    }

    private bool LooseGives(string game, string file) =>
        string.Equals(PenumbraFunc<string, string>("Penumbra.ResolveDefaultPath", game).Replace('/', '\\'), file.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether Penumbra gives a model that's nobody's our files: looked at again now and then (its default collection can be none).</summary>
    private bool LooseReady(double now) {
        if(looseWorks) return true;
        if(now - looseTriedAt < 10 && looseTriedAt >= 0) return false;
        if(!PrepareLeashFiles()) return false;
        try {
            if(looseSkinPictures.Count == 0) {
                if(LooseFilesOf(LeashSkinClassic, now) is not { } classic) return false;   // (being written)
                LooseNote(classic.Paths);
            }
            if(!looseSkinsIn) looseAddedAt = now;
            var there = LoosePicturesIn(LeashSkinClassic);
            var (game, file) = looseSkinPictures.First();
            looseWorks = there && LooseGives(game, file);
            if(!looseWorks && there && now - looseAddedAt < 1) return false;   // (not in place yet)
            looseTriedAt = now;
        } catch(Exception ex) { looseTriedAt = now; Log.Warning($"[props] loose models: {ex}"); }
        if(!looseWorks) Log.Warning("[props] Penumbra's default collection doesn't take our files: stand-ins instead");
        return looseWorks;
    }

    /// <summary>(The game's tick, before its own update) made, swapped, taken away.</summary>
    private void UpdateLoose() {
        if(ownObjects.objectsGoing) return;                             // (unloading: all of them go at once, none made any more - DisposeLoose)
        var now = clock.Elapsed.TotalSeconds;
        try { if(loose.Count > 0) StepLoose(now); } catch(Exception ex) {
            Log.Warning(ex, "[props] loose models: stand-ins instead");
            LooseNone();
            LooseDoubt(now);
        }
        // (always, and after that: what's let go of in this tick isn't seen in this frame any more)
        LooseRetired(now, false);
    }

    private void LooseRetired(double now, bool all) {
        if(looseRetired.Step(now, all) is > 0 and var gone) Log.Warning($"[props] {gone} loose models weren't in the world any more: not destroyed");
    }

    /// <summary>The zone they can be in now. 0: nowhere - turned off, between two places, logged out.</summary>
    private uint LooseZone() => !config.Enabled || !config.RpLoose || BetweenAreas || Objects.LocalPlayer == null ? 0 : Client.TerritoryType;

    /// <summary>(The game's tick) what nobody's asked for since let go of: they've gone, or want another. True: Penumbra's started again,
    /// it has none of our files any more.</summary>
    private bool LooseFilesGone(double now) {
        var gone = looseAgain;
        if(gone) {
            looseAgain = looseTextures = looseSkinsIn = false;
            LooseDoubt(-99);
        }
        looseFiles?.Tidy(now, 2);
        return gone;
    }

    private void StepLoose(double now) {
        if(LooseZone() is var zone && zone == 0) { LooseNone(); return; }
        if(looseIn != zone) { LooseNone(); looseIn = zone; return; }
        if(LooseFilesGone(now)) LooseForget();
        KeyValuePair<(nint Owner, nint Slot), Loose>[] all;
        lock(looseLock) all = loose.ToArray();               // (asked for by the bone update too)
        foreach(var (key, one) in all) {
            if(one.Before != null && renderFrame >= one.BeforeTill) LooseBeforeAway(one);
            // (on someone: gone with them)
            if(now - one.WantedAt > .3 || !ObjectAlive(key.Owner) || key.Slot > 0xFFFF && !ObjectAlive(key.Slot)) {
                lock(looseLock) loose.Remove(key);
                var (had, coming) = (one.Now, one.Next);
                LooseLeaves(one);
                LooseBeforeAway(one);
                LooseAway(had);
                LooseAway(coming);
                continue;
            }
            // (another prop where one was: that one's not to be seen as this)
            if(one.Now is { } other && TypePart(other.Look) != TypePart(one.Look)) { LooseIs(one, null); LooseBeforeAway(one); LooseAway(other); }
            if(one.Next is { } late && late.Look != one.Look) { one.Next = null; LooseAway(late); }
            if(one.Now?.Look == one.Look && one.Next == null) continue;
            // (the leash that was in the hands, just clipped on - or unclipped again: the same one carries on)
            if(one.Now == null && one.Body != 0 && all.FirstOrDefault(o => o.Key.Owner == key.Owner && o.Value != one && o.Value.Body != 0 && o.Value.WantedIn < one.WantedIn && o.Value.Now?.Look == one.Look) is { Value: { Now: { } spare } was }) {
                LooseIs(was, null);
                LooseIs(one, spare);
                if(one.Next is { } late2) { one.Next = null; LooseAway(late2); }
                continue;
            }
            // (not wanted any more, only not gone yet: nothing made for it)
            if(one.Next == null && one.WantedIn < renderFrame - 2) continue;
            if(!LooseReady(now)) continue;
            if(one.Next == null) LooseMake(key.Owner, one, now);
            else {
                LooseArrives(one, one.Next, now);
                if(one.Next == null && one.Now != null && RpSlot(key.Slot)) RpArrived(key.Owner, key.Slot);
            }
        }
    }

    /// <summary>A look's files given to the weapon lent to it. False: not yet - or, with a why, not at all.</summary>
    private bool LooseGiven(LooseSlot slot, string look, nint owner, double now, out string? why) {
        why = null;
        if(slot.Look != look) {
            // (too many new looks at once - someone going through colours: what there is stays for now)
            var skin = !RpType(TypePart(look));
            if(skin && looseFiles?.Has(look) != true && LooksLeft(owner, look) < 1) return false;
            // (written first, a frame or a few: asked for again as long as it's this one that's wanted)
            if(LooseFilesOf(look, now, owner) is not { } written) return false;
            var from = System.Diagnostics.Stopwatch.GetTimestamp();
            var paths = written.Paths;
            if(skin) LooseNote(paths);
            if(!LoosePicturesIn(look, written.Pictures)) { why = "Penumbra didn't take its pictures"; return false; }
            var files = LooseFiles(paths, slot.Weapon);
            (slot.File, slot.Material) = (FileNameOf(paths[LeashModelPath]), skin ? FileNameOf(paths[LeashMaterialPath]) : string.Empty);
            slot.Look = string.Empty;
            var added = PenumbraFunc<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5", $"{LooseTag}{slot.Weapon}", files, string.Empty, 99);
            if(added != 0) { why = $"Penumbra didn't take its files ({added})"; return false; }
            (slot.Look, slot.Model, slot.UsedAt, slot.FiledAt) = (look, files[LooseModelPath(slot.Weapon)], now, now);
            Log.Event("props", $"{look}: files in {written.Ms:0.0} ms off the game's thread, Penumbra's part {System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds:0.0} ms on it");
        }
        // (in place at once - or a moment later, if Penumbra's at something)
        if(slot.Model.Length > 0) {
            if(LooseGives(LooseModelPath(slot.Weapon), slot.Model)) slot.Model = string.Empty;
            else { if(now - slot.FiledAt > 2) { slot.Look = string.Empty; why = "Penumbra doesn't give its files"; } return false; }
        }
        return true;
    }

    private void LooseMake(nint owner, Loose one, double now) {
        if(looseBad.TryGetValue(one.Look, out var till) && now < till) return;
        if(LooseSlotFor(looseSlots, one.Look) is not { } slot) return;   // (all loading: a moment)
        if(!LooseGiven(slot, one.Look, owner, now, out var why)) {
            if(why != null) LooseFails(one.Look, now, why);
            return;
        }
        slot.UsedAt = now;
        var made = MakeWeapon(slot.Weapon);
        if(made == 0) { LooseFails(one.Look, now, "the game made none"); return; }
        slot.Loading++;
        looseMade++;
        one.Next = new LooseModel { Look = one.Look, Model = made, Slot = slot, MadeAt = now, File = slot.File, Material = slot.Material };
    }

    /// <summary>A loose weapon in the world, not seen yet. 0: the game made none.</summary>
    internal static unsafe nint MakeWeapon(ushort weapon) {
        var info = new WeaponCreateInfo { WeaponModelId = new WeaponModelId { Id = weapon, Type = 1, Variant = 1 } };
        CrashNote.Now?.Object("making a loose model");
        var made = Weapon.Create(&info);
        if(made == null) return 0;
        var draw = (DrawObject*)made;
        draw->IsVisible = false;                                 // (till it's known to be ours, and where it goes)
        draw->Object.Rotation = Quaternion.Identity;
        return (nint)made;
    }

    /// <summary>What's wrong with one that's done loading. Null: it came as what it was made for.</summary>
    internal static unsafe string? LooseWrong(LooseModel next, byte state) {
        var file = state == LooseLoaded ? LooseModelFile(next.Model) : null;
        return state != LooseLoaded ? $"not loaded ({state})"
            : file == null || !FileNameOf(file).Equals(next.File, StringComparison.OrdinalIgnoreCase) ? $"came as {(file == null ? "nothing" : FileNameOf(file))}"
            : next.Material.Length > 0 && LooseMaterialFile(next.Model) is { } material && !FileNameOf(material).Equals(next.Material, StringComparison.OrdinalIgnoreCase) ? $"came in {FileNameOf(material)}"
            : ModelPose(next.Model, out _) is var pose && (pose == null || LeashBone(pose, "j_leash_00") < 0 || CumBigType(TypePart(next.Look)) && LeashBoneN(pose, CumBones - 1) < 0) ? "none of our bones" : null;
    }

    private void LooseArrives(Loose one, LooseModel next, double now) {
        var state = LooseState(next.Model);
        if(state != LooseLoaded && state != LooseFailed && now - next.MadeAt < RetiredModels.LoadsAtMost) return;
        if(next.Slot is { } slot) { slot.Loading--; next.Slot = null; }
        var why = LooseWrong(next, state);
        one.Next = null;
        if(why != null) { LooseAway(next); LooseFails(next.Look, now, why); return; }
        var had = one.Now;
        LooseIs(one, next);
        if(had == null || !RpType(TypePart(had.Look))) { LooseAway(had); return; }
        LooseBeforeAway(one);
        lock(looseLock) (one.Before, one.BeforeTill) = (had, renderFrame + 2);
    }

    private void LooseFails(string look, double now, string why) {
        lock(looseLock) looseBad[look] = now + 30;
        LooseDoubt(-99);                                         // (asked afresh whether it can be done at all)
        Log.Warning($"[props] {look} as a loose model: {why} - a stand-in instead for now");
    }

    /// <summary>The only way out for one: hidden at the end of this tick, destroyed in one a moment later, if the world still has it (OwnObjects.cs).
    /// The weapon it's still loading from is taken till it's done.</summary>
    private void LooseAway(LooseModel? one) {
        if(one == null) return;
        var slot = one.Slot;
        looseRetired.Add(one.Model, one.MadeAt, clock.Elapsed.TotalSeconds, slot == null ? null : () => slot.Loading--);
        (one.Model, one.Slot) = (0, null);
    }

    internal static unsafe byte LooseState(nint model) => ((DrawObject*)model)->LoadState;
    internal static unsafe void LooseHidden(nint model) => ((DrawObject*)model)->IsVisible = false;

    // (as the game lets go of its own: what it's drawn with, then itself)
    internal static unsafe void LooseDestroyed(nint model) {
        CrashNote.Now?.Object("destroying a loose model");
        var weapon = (SceneObject*)model;
        weapon->CleanupRender();
        weapon->Dtor(1);
    }

    /// <summary>All of them away.</summary>
    private void LooseNone() {
        if(loose.Count == 0) return;
        Loose[] all;
        lock(looseLock) { all = loose.Values.ToArray(); loose.Clear(); }
        foreach(var one in all) foreach(var model in new[] { one.Now, one.Next, one.Before }) {
            LooseLeaves(one);
            LooseAway(model);
        }
    }

    /// <summary>Penumbra's started again: it has none of our files any more.</summary>
    private void LooseForget() {
        foreach(var slot in looseSlots) slot.Look = string.Empty;
        lock(looseLock) looseBad.Clear();
    }

    /// <summary>All that's in the world now (once round: its last one's next is its first). False: there's no world.</summary>
    internal static unsafe bool InTheWorld(HashSet<nint> there) {
        var world = World.Instance();
        if(world == null) return false;
        foreach(var child in world->Object.ChildObjects) if(child == null || !there.Add((nint)child) || there.Count > 100000) break;
        return true;
    }

    internal static unsafe hkaPose* ModelPose(nint model, out Skeleton* skeleton) {
        skeleton = null;
        if(model == 0 || ((SceneObject*)model)->GetObjectType() != ObjectType.CharacterBase) return null;
        skeleton = ((CharacterBase*)model)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount < 1) return null;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        return pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length > 512 ? null : pose;
    }

    internal static unsafe string? LooseModelFile(nint model) {
        var characterBase = (CharacterBase*)model;
        if(characterBase->SlotCount <= 0 || characterBase->Models == null) return null;
        var first = characterBase->Models[0];
        if(first == null || first->ModelResourceHandle == null) return null;
        var name = ResourcePath(ref first->ModelResourceHandle->ResourceHandle.FileName);
        return string.IsNullOrEmpty(name) ? null : name;
    }

    internal static unsafe string? LooseMaterialFile(nint model) {
        var characterBase = (CharacterBase*)model;
        if(characterBase->SlotCount <= 0 || characterBase->Models == null) return null;
        var first = characterBase->Models[0];
        if(first == null || first->MaterialCount <= 0 || first->Materials == null) return null;
        var material = first->Materials[0];
        if(material == null || material->MaterialResourceHandle == null) return null;
        var name = ResourcePath(ref ((FFXIVClientStructs.FFXIV.Client.System.Resource.Handle.ResourceHandle*)material->MaterialResourceHandle)->FileName);
        return string.IsNullOrEmpty(name) ? null : name;
    }

    /// <summary>A look tuned: made again, what has it.</summary>
    private void LooseAgain(string look) {
        foreach(var slot in looseSlots) if(slot.Look == look) slot.Look = string.Empty;
        lock(looseLock) foreach(var one in loose.Values) if(one.Now is { } now && now.Look == look) now.Look = look + " ";
    }

    /// <summary>Hidden this moment.</summary>
    private void LooseHide(nint owner, nint slot) {
        lock(looseLock) if(loose.TryGetValue((owner, slot), out var one) && one.Now is { Model: not 0 } now) LooseHidden(now.Model);
    }

    /// <summary>Where a prop's model is, for the game: what of it's in sight goes by that, and by how big it's said to be.</summary>
    internal static unsafe void PlaceModel(nint model, Skeleton* skeleton, Vector3 at, float size) {
        var draw = (DrawObject*)model;
        draw->Object.Position = at;
        draw->Object.Rotation = Quaternion.Identity;
        draw->Object.Scale = new Vector3(size);
        draw->Object.IsTransformChanged = true;
        skeleton->Transform.Position = at;
        skeleton->Transform.Rotation = Quaternion.Identity;
        skeleton->Transform.Scale = new Vector3(size);
    }

    private static readonly HashSet<nint> loosePosed = new();    // (this frame)

    /// <summary>(The bone update, last of all) one nobody's put anywhere now isn't seen: put away, it's there a moment longer - its
    /// bones as they come, three times too big.</summary>
    private unsafe void LooseUnposed() {
        if(loose.Count == 0) return;
        lock(looseLock) foreach(var one in loose.Values) { Unposed(one.Now); Unposed(one.Before); }
        static void Unposed(LooseModel? of) {
            if(of is { Model: not 0 } now && !loosePosed.Contains(now.Model)) {
                // (and nothing of it either way, should it be drawn once more)
                if(ModelPose(now.Model, out var skeleton) != null) PlaceModel(now.Model, skeleton, ((DrawObject*)now.Model)->Object.Position, .0001f);
                LooseHidden(now.Model);
            }
        }
    }

    /// <summary>Whether a model's shown. Not IsVisible: that asks for a second flag too, which the game takes off a loose one - so it
    /// said no of one that's seen.</summary>
    internal static unsafe bool ModelShown(nint model) => (((DrawObject*)model)->Flags & 1) != 0;

    /// <summary>Put away: its model goes in the game's next tick.</summary>
    private void LooseDrop(nint owner, nint slot) { lock(looseLock) if(loose.TryGetValue((owner, slot), out var one)) one.WantedAt = -99; }

    /// <summary>(Unloading) gone, on the game's own thread.</summary>
    private void DisposeLoose() {
        if(loose.Count == 0 && looseRetired.Count == 0 && !looseTextures && !looseSkinsIn) return;
        void Gone() {
            LooseNone();
            LooseRetired(clock.Elapsed.TotalSeconds, true);
            if(!looseTextures && !looseSkinsIn) return;
            looseTextures = looseSkinsIn = false;
            foreach(var tag in looseSlots.Where(s => s.Look.Length > 0).Select(s => $"{LooseTag}{s.Weapon}").Append(LooseTag).Append(LooseSkinTag))
                try { PenumbraFunc<string, int, int>("Penumbra.RemoveTemporaryModAll.V5", tag, 99); } catch(Exception) { }
        }
        var job = new LastJob(Gone);
        var done = Framework.RunOnFrameworkThread(job.Run);
        // (not begun by then: called off, or it'd run in the middle of the rest of unloading, or after it. Begun: it's let finish)
        if(!done.Wait(2000) && (job.CallOff() || !done.Wait(5000))) Log.Warning("[props] loose models couldn't be taken away");
    }

    private (int There, int Coming) LooseCount() {
        int weapons = 0, coming = 0;
        lock(looseLock) foreach(var one in loose.Values) { if(one.Now != null) weapons++; else coming++; }
        return (weapons, coming);
    }

    /// <summary>(Dev) /slappy prop dev: what they're drawn with now. old: the other way, or back.</summary>
    private void LooseCommand(string arg) {
        if(!IsDev()) return;
        if(arg.Equals("old", StringComparison.OrdinalIgnoreCase)) { config.RpLoose = !config.RpLoose; Save(); Chat.Print($"[Slappy & Grabby] props, toys, leashes, liquids as {(config.RpLoose ? "weapon models" : "stand-in characters")}"); return; }
        int stand;
        var (weapons, coming) = LooseCount();
        lock(leashActorsLock) stand = leashActors.Count;
        Chat.Print($"[Slappy & Grabby] RP props: {rpItems.Count}. All of ours: weapon models {weapons}{(coming > 0 ? $" ({coming} coming)" : "")}, stand-in characters {stand}. {looseSlots.Count(s => s.Look.Length > 0)} of {looseSlots.Length} weapons lent, {looseMade} made so far{(looseBad.Count > 0 ? $", {looseBad.Count} looks failed" : "")}. {(!config.RpLoose ? "Off." : looseWorks ? "Penumbra gives our files." : "Not checked yet, or Penumbra's default collection is None.")}");
    }
}
