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

// The props as the game's own loose weapons - the ones that stand about as scenery: a model in the world with no character to it, so none of
// the few character slots is taken. Its bones are ours to move, as a stand-in's (LeashActor.cs): that's what's fallen back on where this can't be.
// A model that's nobody's gets the files of Penumbra's default collection: so ours go to every collection, on weapons nothing in the
// game uses. Made and taken away as the game does with its own (CreatePrimary, DestroyPrimary): only in its own tick, on its main thread.
public sealed partial class Plugin {
    // (no item's, no NPC's, in no zone's scenery; one material, no animation or physics of their own. Lent to one look after another: whose
    // files a model has is settled as it's loaded, so a weapon's only taken for that long)
    private static readonly ushort[] LooseWeapons = { 1964, 1965, 1966, 1968, 1970, 1972, 1975, 1976, 1960, 1961, 1951, 1948, 1945, 1933, 1925, 1921, 1919, 1916, 1914, 1910, 1907, 1799, 1707, 509, 619, 690, 693, 1301, 5461, 5521, 551, 1908, 1917, 1918, 1944 };
    private const string LooseTag = "SlappyProps";
    private const byte LooseLoaded = 3, LooseFailed = 4;         // (as the game asks it: IsPrimaryLoaded)

    /// <summary>A weapon lent to a look: its files are that look's.</summary>
    internal sealed class LooseSlot { public required ushort Weapon; public string Look = string.Empty, Model = string.Empty; public double UsedAt, FiledAt; public int Loading; }

    private sealed class LooseModel {
        public required string Look;
        public nint Model;
        public LooseSlot? Slot;                                  // (while it loads)
        public double MadeAt;
    }
    private sealed class Loose {
        public string Look = string.Empty;                       // (wanted now)
        public double WantedAt;
        public LooseModel? Now, Next;                            // (Next: another look's, on its way - what there is stays till it's there)
    }

    private readonly LooseSlot[] looseSlots = LooseWeapons.Select(w => new LooseSlot { Weapon = w }).ToArray();
    private readonly Dictionary<(nint Owner, nint Slot), Loose> loose = new();
    private readonly Dictionary<string, double> looseBad = new();   // (a look that didn't come out: not tried again till then)
    private readonly object looseLock = new();
    private bool looseTextures, looseWorks, looseAgain;
    private double looseTriedAt = -99, looseAddedAt;
    private uint looseIn;
    private int looseMade;

    /// <summary>(The UI, every frame) that look wanted for them: a loose weapon, or a stand-in where that can't be.</summary>
    private void WantRpModel(nint owner, nint slot, string look) {
        if(config.RpLoose) {
            var now = clock.Elapsed.TotalSeconds;
            bool there, can;
            lock(looseLock) {
                can = (looseWorks || now - looseTriedAt > 10 || looseTriedAt < 0) && !(looseBad.TryGetValue(look, out var till) && now < till);
                if(!loose.TryGetValue((owner, slot), out var one)) { if(can) loose[(owner, slot)] = one = new Loose(); }
                there = one?.Now != null;
                if(one != null && (can || there)) (one.Look, one.WantedAt) = (can ? look : one.Now!.Look, now);
            }
            // (a stand-in that's there already stays till the other is)
            if(there || can && LeashActorOf(owner, slot) == 0) return;
        }
        WantLeashActor(owner, slot, look);
    }

    /// <summary>What a prop's drawn with now: the loose weapon, or its stand-in's model. 0: nothing yet.</summary>
    private unsafe nint RpModelOf(nint owner, nint slot) {
        lock(looseLock) if(loose.TryGetValue((owner, slot), out var one) && one.Now is { } now) return TypePart(now.Look) == TypePart(one.Look) ? now.Model : 0;
        var actor = LeashActorOf(owner, slot);
        return actor == 0 ? 0 : (nint)((GameObjectStruct*)actor)->DrawObject;
    }

    private bool RpIsLoose(nint owner, nint slot) { lock(looseLock) return loose.TryGetValue((owner, slot), out var one) && one.Now != null; }

    /// <summary>How many props there's room for: a stand-in's one of the few characters there can be.</summary>
    private int RpRoomFor() => looseWorks && config.RpLoose ? 80 : rpModelsNow;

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
    private static string LooseModelPath(ushort weapon) => $"chara/weapon/w{weapon:0000}/obj/body/b0001/model/w{weapon:0000}b0001.mdl";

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
        if(!RpReady() || rpRigs is not { } rigs || !PrepareLeashFiles()) return false;
        try {
            var pictures = LoosePictures(rpFolder, rigs);
            if(!looseTextures) (looseTextures, looseAddedAt) = (PenumbraFunc<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5", LooseTag, pictures, string.Empty, 99) == 0, now);
            var (game, file) = pictures.First();
            looseWorks = looseTextures && LooseGives(game, file);
            if(!looseWorks && looseTextures && now - looseAddedAt < 1) return false;   // (not in place yet)
            looseTriedAt = now;
        } catch(Exception ex) { looseTriedAt = now; Log.Warning($"[props] loose models: {ex.Message}"); }
        if(!looseWorks) Log.Warning("[props] Penumbra's default collection doesn't take our files: stand-ins instead");
        return looseWorks;
    }

    /// <summary>(The game's tick, before its own update) made, swapped, taken away.</summary>
    private void UpdateLoose() {
        if(loose.Count == 0) return;
        try { StepLoose(clock.Elapsed.TotalSeconds); } catch(Exception ex) {
            Log.Warning(ex, "[props] loose models: stand-ins instead");
            LooseNone(false);
            (looseWorks, looseTriedAt) = (false, clock.Elapsed.TotalSeconds);
        }
    }

    private void StepLoose(double now) {
        // (between two places, logged out: all of them, before the game clears up)
        if(!config.Enabled || !config.RpLoose || BetweenAreas || Objects.LocalPlayer == null) { LooseNone(false); return; }
        if(looseIn != Client.TerritoryType) { LooseNone(true); looseIn = Client.TerritoryType; return; }
        if(looseAgain) { looseAgain = false; LooseForget(); }
        foreach(var (key, one) in loose.ToArray()) {
            if(now - one.WantedAt > .3 || !ObjectAlive(key.Owner)) {
                lock(looseLock) loose.Remove(key);
                LooseAway(one.Now);
                LooseAway(one.Next);
                continue;
            }
            // (another prop where one was: that one's not to be seen as this)
            if(one.Now is { } other && TypePart(other.Look) != TypePart(one.Look)) { lock(looseLock) one.Now = null; LooseAway(other); }
            if(one.Next is { } late && late.Look != one.Look) { one.Next = null; LooseAway(late); }
            if(one.Now?.Look == one.Look && one.Next == null) continue;
            if(!LooseReady(now)) continue;
            if(one.Next == null) LooseMake(one, now); else LooseArrives(one, one.Next, now);
        }
    }

    private unsafe void LooseMake(Loose one, double now) {
        if(looseBad.TryGetValue(one.Look, out var till) && now < till) return;
        if(LooseSlotFor(looseSlots, one.Look) is not { } slot) return;   // (all loading: a moment)
        if(slot.Look != one.Look) {
            var files = LooseFiles(RpPaths(one.Look) ?? throw new InvalidOperationException($"no such prop: {one.Look}"), slot.Weapon);
            slot.Look = string.Empty;
            var added = PenumbraFunc<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5", $"{LooseTag}{slot.Weapon}", files, string.Empty, 99);
            if(added != 0) { LooseFails(one.Look, now, $"Penumbra didn't take its files ({added})"); return; }
            (slot.Look, slot.Model, slot.UsedAt, slot.FiledAt) = (one.Look, files[LooseModelPath(slot.Weapon)], now, now);
        }
        // (in place at once - or a moment later, if Penumbra's at something)
        if(slot.Model.Length > 0) {
            if(LooseGives(LooseModelPath(slot.Weapon), slot.Model)) slot.Model = string.Empty;
            else { if(now - slot.FiledAt > 2) { slot.Look = string.Empty; LooseFails(one.Look, now, "Penumbra doesn't give its files"); } return; }
        }
        slot.UsedAt = now;
        var info = new WeaponCreateInfo { WeaponModelId = new WeaponModelId { Id = slot.Weapon, Type = 1, Variant = 1 } };
        var made = Weapon.Create(&info);
        if(made == null) { LooseFails(one.Look, now, "the game made none"); return; }
        var draw = (DrawObject*)made;
        draw->IsVisible = false;                                 // (till it's known to be ours, and where it goes)
        draw->Object.Rotation = Quaternion.Identity;
        slot.Loading++;
        looseMade++;
        one.Next = new LooseModel { Look = one.Look, Model = (nint)made, Slot = slot, MadeAt = now };
    }

    private unsafe void LooseArrives(Loose one, LooseModel next, double now) {
        var state = ((DrawObject*)next.Model)->LoadState;
        if(state != LooseLoaded && state != LooseFailed && now - next.MadeAt < 6) return;
        if(next.Slot is { } slot) { slot.Loading--; next.Slot = null; }
        var file = state == LooseLoaded ? LooseModelFile(next.Model) : null;
        var why = state != LooseLoaded ? $"not loaded ({state})"
            : file == null || !FileNameOf(file).Equals($"m8146b0001_{TypePart(next.Look)}.mdl", StringComparison.OrdinalIgnoreCase) ? $"came as {(file == null ? "nothing" : FileNameOf(file))}"
            : ModelPose(next.Model, out _) is var pose && (pose == null || LeashBone(pose, "j_leash_00") < 0) ? "none of our bones" : null;
        one.Next = null;
        if(why != null) { LooseAway(next); LooseFails(next.Look, now, why); return; }
        var had = one.Now;
        lock(looseLock) one.Now = next;
        LooseAway(had);
    }

    private void LooseFails(string look, double now, string why) {
        lock(looseLock) looseBad[look] = now + 30;
        // (asked afresh whether it can be done at all)
        looseWorks = false;
        looseTriedAt = -99;
        Log.Warning($"[props] {look} as a loose model: {why} - a stand-in instead for now");
    }

    // (as the game lets go of its own: what it's drawn with, then itself)
    private unsafe void LooseAway(LooseModel? one) {
        if(one == null) return;
        if(one.Slot is { } slot) { slot.Loading--; one.Slot = null; }
        var model = (SceneObject*)one.Model;
        one.Model = 0;
        if(model == null) return;
        model->CleanupRender();
        model->Dtor(1);
    }

    /// <summary>All of them away. moved: the place has changed since - only those the world still has.</summary>
    private void LooseNone(bool moved) {
        if(loose.Count == 0) return;
        Loose[] all;
        lock(looseLock) { all = loose.Values.ToArray(); loose.Clear(); }
        var there = moved ? InTheWorld() ?? new() : null;
        foreach(var one in all) foreach(var model in new[] { one.Now, one.Next }) {
            if(model != null && there != null && !there.Contains(model.Model)) model.Model = 0;
            LooseAway(model);
        }
    }

    /// <summary>Penumbra's started again: it has none of our files any more.</summary>
    private void LooseForget() {
        (looseTextures, looseWorks, looseTriedAt) = (false, false, -99);
        foreach(var slot in looseSlots) slot.Look = string.Empty;
        lock(looseLock) looseBad.Clear();
    }

    /// <summary>All that's in the world now (once round: its last one's next is its first).</summary>
    private static unsafe HashSet<nint>? InTheWorld() {
        var world = World.Instance();
        if(world == null) return null;
        var there = new HashSet<nint>();
        foreach(var child in world->Object.ChildObjects) if(child == null || !there.Add((nint)child) || there.Count > 100000) break;
        return there;
    }

    private static unsafe hkaPose* ModelPose(nint model, out Skeleton* skeleton) {
        skeleton = null;
        if(model == 0 || ((SceneObject*)model)->GetObjectType() != ObjectType.CharacterBase) return null;
        skeleton = ((CharacterBase*)model)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount < 1) return null;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        return pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length > 512 ? null : pose;
    }

    private static unsafe string? LooseModelFile(nint model) {
        var characterBase = (CharacterBase*)model;
        if(characterBase->SlotCount <= 0 || characterBase->Models == null) return null;
        var first = characterBase->Models[0];
        if(first == null || first->ModelResourceHandle == null) return null;
        var name = ResourcePath(ref first->ModelResourceHandle->ResourceHandle.FileName);
        return string.IsNullOrEmpty(name) ? null : name;
    }

    /// <summary>Where a prop's model is, for the game: what of it's in sight goes by that, and by how big it's said to be.</summary>
    private static unsafe void PlaceModel(nint model, Skeleton* skeleton, Vector3 at, float size) {
        var draw = (DrawObject*)model;
        draw->Object.Position = at;
        draw->Object.Rotation = Quaternion.Identity;
        draw->Object.Scale = new Vector3(size);
        draw->Object.IsTransformChanged = true;
        skeleton->Transform.Position = at;
        skeleton->Transform.Rotation = Quaternion.Identity;
        skeleton->Transform.Scale = new Vector3(size);
    }

    private readonly HashSet<nint> loosePosed = new();           // (this frame)

    /// <summary>(The bone update, after the props) one nobody's put anywhere now isn't seen: put away, it's there a moment longer - its
    /// bones as they come, three times too big.</summary>
    private unsafe void LooseUnposed() {
        if(loose.Count == 0) return;
        lock(looseLock) foreach(var one in loose.Values)
            if(one.Now is { Model: not 0 } now && !loosePosed.Contains(now.Model)) {
                // (and nothing of it either way, should it be drawn once more)
                if(ModelPose(now.Model, out var skeleton) != null) PlaceModel(now.Model, skeleton, ((DrawObject*)now.Model)->Object.Position, .0001f);
                ((DrawObject*)now.Model)->IsVisible = false;
            }
    }

    /// <summary>Whether a model's shown. Not IsVisible: that asks for a second flag too, which the game takes off a loose one - so it
    /// said no of one that's seen.</summary>
    private static unsafe bool ModelShown(nint model) => (((DrawObject*)model)->Flags & 1) != 0;

    /// <summary>Put away: its model goes in the game's next tick.</summary>
    private void LooseDrop(nint owner, nint slot) { lock(looseLock) if(loose.TryGetValue((owner, slot), out var one)) one.WantedAt = -99; }

    /// <summary>(Unloading) gone, on the game's own thread.</summary>
    private void DisposeLoose() {
        if(loose.Count == 0 && !looseTextures) return;
        void Gone() {
            LooseNone(false);
            if(!looseTextures) return;
            looseTextures = false;
            foreach(var tag in looseSlots.Where(s => s.Look.Length > 0).Select(s => $"{LooseTag}{s.Weapon}").Append(LooseTag))
                try { PenumbraFunc<string, int, int>("Penumbra.RemoveTemporaryModAll.V5", tag, 99); } catch(Exception) { }
        }
        if(!Framework.RunOnFrameworkThread(Gone).Wait(2000)) Log.Warning("[props] loose models couldn't be taken away");
    }

    /// <summary>(Dev) /slappy prop dev: what they're drawn with now. old: the other way, or back.</summary>
    private void LooseCommand(string arg) {
        if(!IsDev()) return;
        if(arg.Equals("old", StringComparison.OrdinalIgnoreCase)) { config.RpLoose = !config.RpLoose; Save(); Chat.Print($"[Slappy & Grabby] props as {(config.RpLoose ? "weapon models" : "stand-in characters")}"); return; }
        int weapons = 0, coming = 0, stand = 0;
        lock(looseLock) foreach(var one in loose.Values) { if(one.Now != null) weapons++; else coming++; }
        foreach(var item in rpItems.Values) if(!RpIsLoose((nint)item.P.Owner, item.Slot) && LeashActorOf((nint)item.P.Owner, item.Slot) != 0) stand++;
        Chat.Print($"[Slappy & Grabby] props: {rpItems.Count}. Weapon models {weapons}{(coming > 0 ? $" ({coming} coming)" : "")}, stand-in characters {stand}. {looseSlots.Count(s => s.Look.Length > 0)} of {looseSlots.Length} weapons lent, {looseMade} made so far{(looseBad.Count > 0 ? $", {looseBad.Count} looks failed" : "")}. {(!config.RpLoose ? "Off." : looseWorks ? "Penumbra gives our files." : "Not checked yet, or Penumbra's default collection is None.")}");
    }
}
