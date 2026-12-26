using System;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

/// <summary>The one who makes characters of ours and takes them away again: nobody else calls the game for it. When and whether is
/// decided by the rules in OwnObjects.cs.</summary>
/// <param name="hooked">Whether there's a bone update to take them away in.</param>
/// <param name="now">Seconds.</param>
internal sealed class OwnObjects(Func<bool> hooked, Func<double> now) {
    private readonly OwnCharacters characters = new(CharacterIn, HideCharacter, DeleteCharacter);   // every copy made (so none is ever left behind)
    internal int Count => characters.Count;
    internal Own[] All => characters.All;

    // (GPose's own slots: it makes its characters in the first free ones - a hidden one (object 200), you (201), your mount,
    // the others there. Never one of ours in them: one let go of as GPose opened left 200 free after the hidden one was made,
    // and you ended up there - Brio doesn't list 200. And Penumbra, Glamourer and Customize+ take whatever's in 201 for you)
    private const int GposeSlots = 10;
    internal const int MadeSlots = 240;   // (the ones the game makes characters in)

    /// <summary>A new character of ours, in the first free slot past GPose's - taken away with all the others, whatever happens to who
    /// asked for it. Null: there's no room for one.</summary>
    internal unsafe Own? Make(out CharacterStruct* made) {
        made = null;
        var com = ClientObjectManager.Instance();
        if(com == null) return null;
        for(var slot = GposeSlots; slot < MadeSlots; slot++)
            if(com->BattleCharas[slot].ObjectKind == ObjectKind.None) {
                CrashNote.Now?.Object("making a character");
                var index = com->CreateBattleCharacter((uint)slot);
                Presence.Made();
                if(index == 0xFFFFFFFF) return null;
                made = (CharacterStruct*)com->GetObjectByIndex((ushort)index);
                if(made != null) return characters.Made((ushort)index, (nint)made, now());
                Log.Warning($"[own] a character was made in slot {index}, and there's none in it");
                return null;
            }
        return null;
    }

    // (objects of ours taken away: not at once from the UI - queued, and taken away in the bone update once every plugin's
    // done with this frame - see OnRender)
    internal volatile bool objectsGoing;

    private static unsafe nint CharacterIn(ushort index) {
        var com = ClientObjectManager.Instance();
        return com == null ? 0 : (nint)com->GetObjectByIndex(index);
    }

    private static unsafe void HideCharacter(ushort index) => ClientObjectManager.Instance()->GetObjectByIndex(index)->DisableDraw();

    private static unsafe void DeleteCharacter(ushort index) {
        CrashNote.Now?.Object("deleting a character");
        ClientObjectManager.Instance()->DeleteObjectByIndex(index, 0);
    }

    // (taken away in two steps: hidden at once - the game takes its model down, and what hangs on it: its gear's effects -
    // and only a moment later deleted. Deleted outright, an effect on its gear - a headpiece's glow - could still be in
    // the middle of being drawn on the game's own threads: it crashed)
    internal void LetGo(Own own) =>
        characters.LetGo(own, now(), objectsGoing || !hooked());   // (no hook: nothing would ever empty the queue)

    /// <summary>Done once all let go of by now are gone. Their Penumbra collections go this way: never while something's still drawn with
    /// them - nor in the tick they were made in (Penumbra fills a new one in its next tick, and said "no cache exists" of one gone by then).</summary>
    internal void OnceGone(Action then) => characters.OnceGone(then);

    /// <summary>One of ours let go of - hidden, and there a moment still.</summary>
    internal bool ObjectGoing(nint obj) => characters.Going(obj);

    internal void DeleteQueuedObjects() => characters.Step(now(), objectsGoing);
}
