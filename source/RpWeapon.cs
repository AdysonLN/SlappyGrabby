using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace GrabbySlappy;

// Everything of ours that's seen in the world - the props, the phone and its stick, toys, leashes, the liquids - as the game's own loose weapons: the ones that stand about as scenery: a model in the world with no character to it, so none of
// the few character slots is taken. Its bones are ours to move, as a stand-in's (StandIns.cs): that's what's fallen back on where this can't be.
// A model that's nobody's gets the files of Penumbra's default collection: so ours go to every collection, on weapons nothing in the
// game uses. What poses them knows each by a body of its own (LooseBody): laid out as a character is, with nothing in it but where it is and
// its model - ours, in none of the game's lists, never a character. Made and taken away as the game does with its own (CreatePrimary, DestroyPrimary): only in its own tick, on its main thread.
/// <summary>What a prop, a leash, a toy, a liquid is drawn with, by whose it is and what for: a loose weapon, or a stand-in where that can't be.</summary>
internal sealed class PropModels(Settings config, OwnObjects ownObjects, LooseModels looseModels, LooseLooks looks, StandIns standIns) {
    private const int RpModelsEver = 400, RpModelsLeast = 60, RpModelsSpare = 150;   // (props with a model at once, everyone's; never fewer; what's left free for people to come)

    /// <summary>Loose weapons can be had: our files reach them.</summary>
    internal bool Works => looks.Works;
    /// <summary>...and are wanted.</summary>
    internal bool Loose => looks.Works && config.RpLoose;
    internal void PenumbraStarted() => looks.PenumbraStarted();

    /// <summary>(The UI, every frame) that look wanted for them: a loose weapon, or a stand-in where that can't be.</summary>
    internal void Want(nint owner, nint slot, string look) {
        if(config.RpLoose && !config.LeashVanillaTest && looseModels.LooseWant(owner, slot, look)) return;
        if(slot is >= RpTestSlot and < RpTestSlot + RpTestMost + RpMost) return;   // (hundreds of characters for it: never)
        standIns.WantStandIn(owner, slot, look);
    }

    /// <summary>What that's posed by, once it's there: a loose weapon's body, or its stand-in. 0: nothing yet.</summary>
    internal nint Of(nint holder, nint leashed) {
        if(looseModels.LooseOf(holder, leashed) is { } one) return LooseModels.LooseIsIt(one) ? one.Body : 0;
        return standIns.StandInOf(holder, leashed);
    }

    /// <summary>What a prop's drawn with now: the loose weapon, or its stand-in's model. 0: nothing yet.</summary>
    internal unsafe nint ModelOf(nint owner, nint slot) {
        if(looseModels.LooseOf(owner, slot) is { } one) return LooseModels.LooseIsIt(one) ? one.Now!.Model : 0;
        var actor = standIns.StandInOf(owner, slot);
        return actor == 0 ? 0 : (nint)((GameObjectStruct*)actor)->DrawObject;
    }

    /// <summary>...what it's posed by.</summary>
    internal Posable By(nint owner, nint slot) => new(ModelOf(owner, slot), standIns.StandInOf(owner, slot));
    /// <summary>...and the one that's just been taken over from, a frame or two more.</summary>
    internal Posable Before(nint owner, nint slot) => new(looseModels.RpModelBefore(owner, slot));

    /// <summary>The stand-in it's drawn with, where it can't be a loose weapon. 0: none.</summary>
    internal nint StandInOf(nint owner, nint slot) => standIns.StandInOf(owner, slot);

    internal bool IsLoose(nint owner, nint slot) => looseModels.LooseOf(owner, slot) != null;

    /// <summary>How many props there's room for: a stand-in's one of the few characters there can be.</summary>
    /// (A loose one: as many as there's use for, while the game's list has places - LooseModels.cs. Ours are in what's counted there)
    /// <param name="tests">Test props: as many more.</param>
    /// <param name="standIns">...as stand-ins.</param>
    internal int RoomFor(int tests, int standIns) => Loose ? Math.Clamp(LooseModels.SkeletonsFull - RpModelsSpare - looseModels.SkeletonsOthers, RpModelsLeast, RpModelsEver) + tests : standIns;

    /// <summary>What they have there hidden this moment: its loose model, its stand-in.</summary>
    internal void HideNow(nint owner, nint slot) {
        looseModels.LooseHide(owner, slot);
        standIns.Hide(owner, slot);
    }

    /// <summary>What's drawn for them is what it should be: only then is it shown.</summary>
    internal bool StandInChecked(nint holder, nint leashed) => IsLoose(holder, leashed) || standIns.StandInChecked(holder, leashed);   // (a loose one: looked at as it came, LooseWrong)

    /// <summary>(Bone update) what's posed for these two seen - a stand-in only once its model's checked, hidden again while it's another's.</summary>
    internal unsafe void ShowStandIn(nint actor, nint holder, nint leashed) {
        var shown = ((GameObjectStruct*)actor)->DrawObject;
        if(shown == null) return;
        var ready = StandInChecked(holder, leashed);
        if(shown->IsVisible != ready) shown->IsVisible = ready;
    }

    /// <summary>(Bone update) theirs with that look, asked for and put there as big as this: seen once its model's checked, ready for its bones.
    /// False: it isn't there yet.</summary>
    /// <param name="look">None: it's been asked for already.</param>
    /// <param name="fade">How see-through. None: left as it is.</param>
    internal bool StandInFor(nint holder, nint slot, string? look, Vector3 at, float size, float? fade, out StandInFrame stand, [System.Runtime.CompilerServices.CallerMemberName] string reader = "") {
        if(look != null) Want(holder, slot, look);
        if(!StandInFrame.Find(Of(holder, slot), out stand, reader)) return false;
        stand.Show(StandInChecked(holder, slot));
        if(fade is { } to) stand.Fade(to);
        stand.Place(at, size);
        return true;
    }

    /// <summary>A skin tuned: what has it is made again.</summary>
    internal void SkinTuned(string skin) {
        standIns.SkinTuned(skin);
        looks.Drop(look => SkinPart(look) == skin);              // (being written as it was: again)
        looseModels.LooseAgain(look => !looks.IsProp(look) && SkinPart(look) == skin);
    }

    /// <summary>(Unloading) gone, on the game's own thread. The phone's light with them.</summary>
    internal void End(bool phoneLit, Action unlight) {
        if(!looseModels.LooseAny && ownObjects.Retired == 0 && !phoneLit && !looks.Has) return;
        void Gone() {
            looseModels.LooseNone();
            unlight();
            ownObjects.StepRetired(true);
            looks.LooseGone(looseModels.LooseLent.ToArray());
        }
        var job = new LastJob(Gone);
        var done = Framework.RunOnFrameworkThread(job.Run);
        // (not begun by then: called off, or it'd run in the middle of the rest of unloading, or after it. Begun: it's let finish)
        if(!done.Wait(2000) && (job.CallOff() || !done.Wait(5000))) Log.Warning("[props] loose models and the phone's light couldn't be taken away");
    }

    /// <summary>(Dev) how many models the liquids have: made, ready, shown now - and how many of them for what's kept.</summary>
    internal (int Made, int Ready, int Shown, int Kept) Liquids() {
        var (made, ready, shown, kept) = standIns.Liquids();
        foreach(var (_, slot, look, model, _) in looseModels.LooseAll()) if(CumType(TypePart(look))) {
            made++;
            if(FluidSlots.Lying(slot)) kept++;
            if(model == 0) continue;
            ready++;
            if(ModelShown(model)) shown++;
        }
        return (made, ready, shown, kept);
    }

    /// <summary>(Dev) /slappy prop dev: what they're drawn with now.</summary>
    internal void Tell(int props) {
        var (weapons, coming) = looseModels.LooseCount();
        Chat.Print($"[Slappy & Grabby] RP props: {props}. All of ours: weapon models {weapons}{(coming > 0 ? $" ({coming} coming)" : "")}, stand-in characters {standIns.Count}. {looseModels.LooseLent.Count()} of {looseModels.LooseWeaponsAll} weapons lent, {looseModels.LooseMade} made so far{(looseModels.LooseFailures > 0 ? $", {looseModels.LooseFailures} looks failed" : "")}. {(!config.RpLoose ? "Off." : Works ? "Penumbra gives our files." : "Not checked yet, or Penumbra's default collection is None.")}");
        // (each by whose it is and what for: one that's left over is found by that)
        foreach(var (owner, slot, look, model, ago) in looseModels.LooseAll())
            Chat.Print($"  {Whose(owner)}, slot {(slot > 0xFFFF ? $"on {Whose(slot)}" : slot)}: {look}, {(model != 0 ? "there" : "coming")}, asked for {ago:0.0} s ago");
        string Whose(nint who) => who == Objects.LocalPlayer?.Address ? "you" : Presence.Place(who) is >= 0 and var place ? $"object {place}" : "somebody who's gone";
    }
}

/// <summary>What a look's files are for a loose weapon: written, given to Penumbra for everybody, taken back.</summary>
/// <param name="pack">The props'.</param>
/// <param name="leash">The leash's, which phones, toys and liquids are drawn with too.</param>
internal sealed class LooseLooks(Settings config, FilesAhead filesAhead, PropPack pack, StandInLooks leash) {
    private const string LooseTag = "SlappyProps", LooseSkinTag = "SlappyPropSkins";
    private bool looseTextures, looseWorks, looseAgain;
    private double looseTriedAt = -99, looseAddedAt;

    /// <summary>Penumbra gives our files to a model that's nobody's.</summary>
    internal bool Works => looseWorks;
    /// <summary>It has some of ours.</summary>
    internal bool Has => looseTextures || looseSkinsIn;
    /// <summary>Penumbra's started again.</summary>
    internal void PenumbraStarted() => looseAgain = true;
    internal bool IsProp(string look) => pack.Has(TypePart(look));

    /// <summary>Penumbra gives our files, or it's to be tried (again).</summary>
    internal bool LooseMay(double now) => looseWorks || now - looseTriedAt > 10 || looseTriedAt < 0;

    /// <summary>...asked afresh whether it does: at once, or a while after then.</summary>
    internal void LooseDoubt(double triedAt) => (looseWorks, looseTriedAt) = (false, triedAt);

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
        if(owner != 0 && !pack.Has(TypePart(look))) leash.TakeLook(owner, look);
        // (its colours by the settings, as they are now: made here)
        var prop = pack.Has(TypePart(look));
        var pictures = prop && !looseTextures;
        var bytes = prop || SkinPart(look) == LeashSkinClassic ? null : leash.SkinMaterialBytes(look);
        return () => {
            var from = System.Diagnostics.Stopwatch.GetTimestamp();
            var paths = LoosePaths(look, bytes);
            return new(paths, pictures && pack.Rigs is { } rigs ? LoosePictures(pack.Folder, rigs) : null, System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
        };
    });

    /// <summary>(Off the game's thread) a look's files, for a loose weapon - its material (none: the leash's own) written out.</summary>
    private Dictionary<string, string> LoosePaths(string look, byte[]? skin) {
        if(pack.Has(TypePart(look))) return pack.Paths(look) ?? throw new InvalidOperationException($"no such prop: {look}");
        var folder = Path.Combine(Interface.GetPluginConfigDirectory(), "leash", "loose");
        Directory.CreateDirectory(folder);
        if(!looseOldGone) {
            looseOldGone = true;
            WrittenFiles.OldGone(folder, "loose_*.mtrl");
        }
        var bytes = LooseRenamed(skin ?? File.ReadAllBytes(leash.BasePaths[LeashMaterialPath]));
        var material = Path.Combine(folder, $"loose_{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16].ToLowerInvariant()}.mtrl");
        WrittenFiles.Put(material, bytes);
        var paths = leash.PathsFor(look, material);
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
        if(pack.Has(TypePart(look))) {
            if(!looseTextures && pack.Rigs is { } rigs) looseTextures = PenumbraFunc<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5", LooseTag, pictures ?? LoosePictures(pack.Folder, rigs), string.Empty, 99) == 0;
            return looseTextures;
        }
        if(!looseSkinsIn) looseSkinsIn = PenumbraFunc<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5", LooseSkinTag, new Dictionary<string, string>(looseSkinPictures), string.Empty, 99) == 0;
        return looseSkinsIn;
    }

    /// <summary>A weapon's files taken back: it's its own again, for whoever holds one.</summary>
    internal void LooseBack(ushort weapon) => PenumbraFunc<string, int, int>("Penumbra.RemoveTemporaryModAll.V5", $"{LooseTag}{weapon}", 99);

    private bool LooseGives(string game, string file) =>
        string.Equals(PenumbraFunc<string, string>("Penumbra.ResolveDefaultPath", game).Replace('/', '\\'), file.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether Penumbra gives a model that's nobody's our files: looked at again now and then (its default collection can be none).</summary>
    internal bool LooseReady(double now) {
        if(looseWorks) return true;
        if(now - looseTriedAt < 10 && looseTriedAt >= 0) return false;
        if(!leash.PrepareLeashFiles()) return false;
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

    /// <summary>The zone they can be in now. 0: nowhere - turned off, between two places, logged out.</summary>
    internal uint LooseZone() => !config.Enabled || !config.RpLoose || BetweenAreas || Objects.LocalPlayer == null ? 0 : Client.TerritoryType;

    /// <summary>(The game's tick) what nobody's asked for since let go of: they've gone, or want another. True: Penumbra's started again,
    /// it has none of our files any more.</summary>
    internal bool LooseFilesGone(double now) {
        var gone = looseAgain;
        if(gone) {
            looseAgain = looseTextures = looseSkinsIn = false;
            LooseDoubt(-99);
        }
        looseFiles?.Tidy(now, 2);
        return gone;
    }

    /// <summary>A look's files given to the weapon lent to it. False: not yet - or, with a why, not at all.</summary>
    internal bool LooseGiven(LooseModels.LooseSlot slot, string look, nint owner, double now, out string? why) {
        why = null;
        if(slot.Look != look) {
            // (too many new looks at once - someone going through colours: what there is stays for now)
            var skin = !pack.Has(TypePart(look));
            if(skin && looseFiles?.Has(look) != true && leash.LooksLeft(owner, look) < 1) return false;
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
            slot.Lent = true;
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

    /// <summary>What's wrong with one that's done loading. Null: it came as what it was made for.</summary>
    internal static unsafe string? LooseWrong(LooseModels.LooseModel next, byte state) {
        var file = state == OwnObjects.LooseLoaded ? LooseModelFile(next.Model) : null;
        return state != OwnObjects.LooseLoaded ? $"not loaded ({state})"
            : file == null || !FileNameOf(file).Equals(next.File, StringComparison.OrdinalIgnoreCase) ? $"came as {(file == null ? "nothing" : FileNameOf(file))}"
            : next.Material.Length > 0 && LooseMaterialFile(next.Model) is { } material && !FileNameOf(material).Equals(next.Material, StringComparison.OrdinalIgnoreCase) ? $"came in {FileNameOf(material)}"
            : ModelPose(next.Model, out _) is var pose && (pose == null || LeashBone(pose, "j_leash_00") < 0 || CumBigType(TypePart(next.Look)) && !RpIsBake(next.Look) && LeashBoneN(pose, CumBones - 1) < 0) ? "none of our bones" : null;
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

    /// <summary>Those being written as they were: again.</summary>
    internal void Drop(Predicate<string> which) => looseFiles?.Drop(which);

    /// <summary>(Unloading) all of it taken back.</summary>
    /// <param name="lent">The weapons that have a look's.</param>
    internal void LooseGone(IEnumerable<ushort> lent) {
        if(!looseTextures && !looseSkinsIn) return;
        looseTextures = looseSkinsIn = false;
        foreach(var tag in lent.Select(weapon => $"{LooseTag}{weapon}").Append(LooseTag).Append(LooseSkinTag))
            try { PenumbraFunc<string, int, int>("Penumbra.RemoveTemporaryModAll.V5", tag, 99); } catch(Exception) { }
    }
}
