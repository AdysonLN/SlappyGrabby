using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

/// <summary>Whose skin is there, and for how long: read from the models they're drawn with, kept as points and as a surface.</summary>
internal static unsafe partial class SkinLibrary {
    // (what it's told by the rest)
    internal static Func<bool> surfacesOn = () => false;
    internal static Func<nint, bool> heldBy = _ => false;

    /// <summary>Before any skin's asked for.</summary>
    /// <param name="surfaces">Whether the skin's wanted as a surface too.</param>
    /// <param name="held">Whether one of your hands holds them (or is reaching to).</param>
    internal static void UseSkins(Func<bool> surfaces, Func<nint, bool> held) => (surfacesOn, heldBy) = (surfaces, held);

    /// <summary>That one's skin has been let go of: what was made from it goes too, it would keep it.</summary>
    internal static event Action<nint>? SkinDropped;

    internal static void SkinLetGo(nint who) => SkinDropped?.Invoke(who);

    internal static readonly ConcurrentDictionary<nint, SkinCloud> skins = ByAddress.Shared<SkinCloud>();
    internal static int skinReads;   // (every reading of anyone's skin, counted - SkinCloud.Read)

    /// <summary>That one's skin as it was read. Null: none, or not through yet. (Any thread. Asked for with RequestSkin.)</summary>
    internal static SkinCloud? Skin(nint actor) => skins.TryGetValue(actor, out var cloud) && cloud.Done ? cloud : null;

    /// <summary>Whether that one's skin is being read right now: there's none till it's through.</summary>
    internal static bool SkinBeingRead(nint actor) => skins.TryGetValue(actor, out var cloud) && !cloud.Done;

    internal static int SkinCount => skins.Count;

    private const long SkinKeptMs = 120_000;       // (nobody's asked for it this long: every hold, every look of the mouse asks...)
    private const float SkinKeptWithin = 15f;      // (...and they're gone, or further from the camera than this)
    internal static long skinsTidiedAt;

    /// <summary>Skins let go of, of those who've gone or are far off: some MB each. Wanted again, they're read again.</summary>
    internal static void TidySkins() {
        var now = Environment.TickCount64;
        if(now - skinsTidiedAt is >= 0 and < 5000) return;
        skinsTidiedAt = now;
        foreach(var (who, cloud) in skins) {
            if(!cloud.Done || now - cloud.CheckedAt < SkinKeptMs || Presence.Has(who) && !FarAway(who, SkinKeptWithin)) continue;
            if(!skins.TryRemove(new KeyValuePair<nint, SkinCloud>(who, cloud))) continue;
            skinUpgrades.Remove(who);
            SkinLetGo(who);
        }
    }

    internal static void ForgetSkins() { skins.Clear(); skinUpgrades.Clear(); tailKnown.Clear(); }

    /// <summary>The race the character is drawn as (its skeleton: 1801 = Viera woman...) - what the game reshapes models
    /// to. From the drawn body itself, not the character's settings (those can say another race: Glamourer, Mare...).</summary>
    internal static unsafe ushort DrawnRace(nint actor, out string from) {
        from = "settings";
        var customize = (byte*)&((GameCharacter*)actor)->DrawData.CustomizeData;
        var fromSettings = RaceDeformer.RaceCode(customize[0], customize[1], customize[4]);
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return fromSettings;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return fromSettings;
        var drawn = ((Human*)characterBase)->RaceSexId;
        if(drawn < 101 || drawn > 1899) return fromSettings;
        from = drawn == fromSettings ? "skeleton" : $"skeleton; settings say {fromSettings:0000}";
        return drawn;
    }

    /// <summary>Every model file the character is drawn with (disk paths for mods, game paths otherwise).</summary>
    internal static unsafe List<string> ModelFiles(nint actor) => ModelFiles(actor, null);

    /// <summary>The same - and each one's shape keys and attributes switched on as drawn now (a modded body's flat chest
    /// is often a shape of its big one; a part hidden, an attribute off).</summary>
    internal static unsafe List<string> ModelFiles(nint actor, Dictionary<string, (uint Attributes, uint Shapes)>? masks) {
        var files = new List<string>();
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return files;
        var characterBase = (CharacterBase*)draw;
        for(var i = 0; i < characterBase->SlotCount; i++) {
            var model = characterBase->Models[i];
            if(model == null || model->ModelResourceHandle == null) continue;
            var name = ResourcePath(ref model->ModelResourceHandle->ResourceHandle.FileName);
            var bar = name.LastIndexOf('|');
            if(bar >= 0) name = name[(bar + 1)..];
            if(name.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) && !files.Contains(name)) {
                files.Add(name);
                if(masks != null) masks[name] = (model->EnabledAttributeIndexMask, model->EnabledShapeKeyIndexMask);
            }
        }
        return files;
    }

    /// <summary>Starts reading a character's skin (once): the skeleton's rest pose here, the models in the background.</summary>
    internal static readonly Dictionary<nint, (SkinCloud Old, SkinCloud New)> skinUpgrades = ByAddress.Map<(SkinCloud Old, SkinCloud New)>();
    internal static unsafe void RequestSkin(nint actor, bool ghostHand = false) {
        string? signature = null;
        var beside = false;
        var now = Environment.TickCount64;
        if(skins.TryGetValue(actor, out var old)) {
            if(!old.Done) return;
            if(skinUpgrades.TryGetValue(actor, out var coming)) {
                if(!ReferenceEquals(coming.Old, old)) skinUpgrades.Remove(actor);
                else if(coming.New.Done) {
                    skinUpgrades.Remove(actor);
                    skins.TryUpdate(actor, coming.New, old);
                    return;
                } else ghostHand = false;   // (on its way)
            }
            var upgrade = ghostHand && !old.IncludeGhostHand;
            // check for outfit changes twice a second; load hand faces on the first preview
            if(!upgrade && now - old.CheckedAt < 500) return;
            old.CheckedAt = now;
            signature = Signature(actor);
            if(!upgrade && signature == old.Signature) return;
            if(signature != old.Signature && LoggingOn && actor == (SelfActor()?.Address ?? 0))
                Log.Trace("skin", $"yours read again - what's worn changed:\n  was {old.Signature}\n  now {signature}");
            ghostHand |= old.IncludeGhostHand;
            // (only the ghost's hand to add: read beside the one in use, and put in its place once it's done - taken away
            // first, everything on the skin was without it meanwhile)
            if(upgrade && signature == old.Signature) beside = true;
            else if(!skins.TryRemove(new KeyValuePair<nint, SkinCloud>(actor, old))) return;
        }
        var cloud = new SkinCloud { Signature = signature ?? Signature(actor), CheckedAt = now, IncludeGhostHand = ghostHand };
        if(beside) {
            ByAddress.MakeRoom(skinUpgrades, 32, actor);
            skinUpgrades[actor] = (old!, cloud);
        } else if(!skins.TryAdd(actor, cloud)) return;
        try {
            var pose = Pose(actor, out _);
            var files = ModelFiles(actor, cloud.Masks);
            if(pose != null) {
                var bones = pose->Skeleton->Bones;
                var parents = pose->Skeleton->ParentIndices;
                for(var i = 0; i < bones.Length; i++) {
                    var name = bones[i].Name.String;
                    if(string.IsNullOrEmpty(name)) continue;
                    cloud.Rest[name] = RestTransform(pose, i);
                    if(parents[i] >= 0 && parents[i] < bones.Length && bones[parents[i]].Name.String is { } parent) cloud.Parents[name] = parent;
                }
                // (and the other skeletons' bones: the ears in the face's, the tail in its own)
                AddOtherSkeletons(actor, cloud.Rest, cloud.Parents);
                cloud.Race = DrawnRace(actor, out var raceFrom);
                cloud.RaceFrom = raceFrom;
            }
            if(pose == null || files.Count == 0) {
                cloud.Note = $"Nothing to read: {files.Count} models, skeleton {(pose == null ? "missing" : "ok")}.";
                cloud.Done = true;
                return;
            }
            var objectIndex = ((GameCharacter*)actor)->GameObject.ObjectIndex;
            var collection = ghostHand || files.Exists(Path.IsPathRooted) ? CollectionOf(objectIndex) : null;
            Background.Run("skin", _ => ReadSkin(actor, objectIndex, collection, cloud, files, ghostHand));
        } catch(Exception ex) {
            Log.Warning(ex, "Couldn't start reading the skin.");
            cloud.Note = "Couldn't start reading the skin.";
            cloud.Done = true;
        }
    }

    /// <summary>What a character is drawn with: race + model files (the models change with outfits, race, mods).</summary>
    internal static unsafe string Signature(nint actor) {
        try {
            var masks = new Dictionary<string, (uint Attributes, uint Shapes)>();
            var files = ModelFiles(actor, masks);
            return $"{DrawnRace(actor, out _)}|{string.Join("|", files.Select(f => masks.TryGetValue(f, out var m) ? $"{f}#{m.Attributes:x}#{m.Shapes:x}" : f))}";
        } catch {
            return string.Empty;
        }
    }

    // (each one's tail as last read: kept while their skin's read again - an outfit / redraw - so a tail leash doesn't jump
    // to the throat and the tail's circles don't go meanwhile)
    internal static readonly ConcurrentDictionary<nint, bool> tailKnown = ByAddress.Shared<bool>();

    /// <summary>Whether they have a tail to take hold of: their skin read (asked for here if it isn't), and some of it
    /// follows the tail's bones. A tail hidden by a mod, or tail bones on a race without one (IVCS skeletons): none.
    /// Being read again: as it was last read.</summary>
    internal static bool HasTailMesh(nint actor) {
        if(actor == 0 || IsCompanion(actor)) return false;   // (a minion: no skin of ours)
        RequestSkin(actor);
        if(Skin(actor) is { } cloud) {
            if(!tailKnown.TryGetValue(actor, out var was) || was != cloud.HasTail) tailKnown[actor] = cloud.HasTail;
            return cloud.HasTail;
        }
        return tailKnown.TryGetValue(actor, out var last) && last;
    }
}
