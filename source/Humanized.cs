using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using SceneObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;

namespace GrabbySlappy;

// Pets drawn as people: a minion, mount, chocobo or summon isn't a person - but Glamourer (synced by Mare) can draw one
// as one. Drawn as a person, it's held, carried, kissed and leashed as one - by what's drawn, not what it is underneath:
// its own data stays a pet's, only the model drawn is a person's. (No copy of one is ever made: a copy is a new battle
// character, and a pet's data laid over one writes past its end.)
// (Based on a contribution by noidontwantowork.)
public sealed partial class Plugin {
    /// <summary>What's drawn for it now is a person's model (whatever made it so - Glamourer, Mare).</summary>
    internal static unsafe bool DrawIsHuman(nint actor) {
        if(actor == 0) return false;
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != SceneObjectType.CharacterBase) return false;
        return ((CharacterBase*)draw)->GetModelType() == CharacterBase.ModelType.Human;
    }

    /// <summary>A pet of some kind underneath - a minion, mount, ornament, chocobo or summon.</summary>
    internal static unsafe bool IsPetKind(nint actor) {
        if(actor == 0) return false;
        var obj = &((GameCharacter*)actor)->GameObject;
        return obj->ObjectKind switch {
            ObjectKind.Mount or ObjectKind.Companion or ObjectKind.Ornament or ObjectKind.CardStand or ObjectKind.FollowMount => true,
            // (summons and chocobos are battle NPCs - told from real ones by their sub kind)
            ObjectKind.BattleNpc => obj->BattleNpcSubKind is BattleNpcSubKind.Pet or BattleNpcSubKind.Buddy,
            _ => false,
        };
    }

    /// <summary>A pet, drawn as a person.</summary>
    internal static bool IsHumanizedPet(nint actor) => IsPetKind(actor) && DrawIsHuman(actor);

    /// <summary>It plays its own animations (a player, or a pet drawn as a person): only its base is ours to change -
    /// one played for it is played over by its own.</summary>
    internal static unsafe bool DrivesOwnTimeline(nint actor) =>
        actor != 0 && (((GameCharacter*)actor)->GameObject.ObjectKind == ObjectKind.Pc || IsHumanizedPet(actor));

    /// <summary>We're leading it - placed by us, or held standing.</summary>
    private bool LedByUs(nint actor) => heldPlayers.Holds(actor) || idled.ContainsKey(actor);
}
