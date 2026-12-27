using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

/// <summary>An NPC's look, as the game has it (enough to make it again anywhere).</summary>
internal sealed class NpcLook {
    public int ModelChara, ModelSkeleton;
    public CustomizeData Customize;
    public readonly EquipmentModelId[] Equipment = new EquipmentModelId[10];
    public readonly WeaponModelId[] Weapons = new WeaponModelId[2];
}

/// <summary>Captures, compares, and applies native FFXIV character appearance and gear data on NPC copies.</summary>
internal static class CopyLooks {
    internal static unsafe NpcLook LookOf(CharacterStruct* source) {
        var look = new NpcLook {
            ModelChara = source->ModelContainer.ModelCharaId, ModelSkeleton = source->ModelContainer.ModelSkeletonId,
            Customize = source->DrawData.CustomizeData,
        };
        for(var slot = 0; slot < 10; slot++) look.Equipment[slot] = source->DrawData.Equipment((DrawDataContainer.EquipmentSlot)slot);
        for(var slot = 0; slot < 2; slot++) look.Weapons[slot] = source->DrawData.Weapon((DrawDataContainer.WeaponSlot)slot).ModelId;
        return look;
    }

    /// <summary>The copy's look (body and gear) is the NPC's.</summary>
    internal static unsafe bool LooksRight(CharacterStruct* clone, NpcLook look) {
        var wanted = look.Customize;
        var a = (byte*)&wanted;
        var b = (byte*)&clone->DrawData.CustomizeData;
        for(var i = 0; i < sizeof(CustomizeData); i++) if(a[i] != b[i]) return false;
        for(var slot = 0; slot < 10; slot++) {
            var w = look.Equipment[slot];
            var pa = (byte*)&w;
            var pb = (byte*)Unsafe.AsPointer(ref clone->DrawData.Equipment((DrawDataContainer.EquipmentSlot)slot));
            for(var i = 0; i < sizeof(EquipmentModelId); i++) if(pa[i] != pb[i]) return false;
        }
        return clone->ModelContainer.ModelCharaId == look.ModelChara;
    }

    /// <summary>Puts a look on a copy (before it's first drawn).</summary>
    internal static unsafe void ApplyLook(CharacterStruct* clone, NpcLook look) {
        clone->ModelContainer.ModelCharaId = look.ModelChara;
        clone->ModelContainer.ModelSkeletonId = look.ModelSkeleton;
        clone->DrawData.CustomizeData = look.Customize;
        for(var slot = 0; slot < 10; slot++) clone->DrawData.Equipment((DrawDataContainer.EquipmentSlot)slot) = look.Equipment[slot];
        for(var slot = 0; slot < 2; slot++) clone->DrawData.Weapon((DrawDataContainer.WeaponSlot)slot).ModelId = look.Weapons[slot];
    }
}
