using System;
using System.Numerics;

namespace GrabbySlappy;

// A leash's look is a key: its type (left out: the chain), its skin, its handle's colour (left out: the skin's own) -
// "gold", "gold|5a1020", "leather/gold|5a1020" (sRGB hex)
/// <summary>What a look's key says, and the names of the files every one of them has.</summary>
internal static class LookKeys {
    internal const string LeashSkinClassic = "classic";
    internal const string LeashTypeChain = "chain";

    /// <summary>The type part of a look's key ("leather/gold|5a1020" - no type: the chain).</summary>
    internal static string TypePart(string key) => key.IndexOf('/') is var slash and >= 0 ? key[..slash] : LeashTypeChain;

    /// <summary>The skin part of a look's key.</summary>
    internal static string SkinPart(string key) {
        var slash = key.IndexOf('/');
        var rest = slash >= 0 ? key[(slash + 1)..] : key;
        return rest.IndexOf('|') is var bar and >= 0 ? rest[..bar] : rest;
    }

    /// <summary>The handle colour of a look's key (sRGB, 0..1) - null: the skin's own leather.</summary>
    internal static Vector3? HandlePart(string key) {
        var bar = key.IndexOf('|');
        if(bar < 0 || key.Length - bar - 1 != 6 || !uint.TryParse(key[(bar + 1)..], System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return null;
        return new Vector3((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF) / 255f;
    }

    internal static string LookKey(string skin, Vector3? handle) => LookKey(LeashTypeChain, skin, handle);

    internal static string LookKey(string type, string skin, Vector3? handle) {
        var key = type == LeashTypeChain ? skin : $"{type}/{skin}";
        if(handle is not { } c) return key;
        int R(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);
        return $"{key}|{R(c.X):x2}{R(c.Y):x2}{R(c.Z):x2}";
    }

    internal const string LeashMaterialPath = "chara/monster/m8146/obj/body/b0001/material/v0001/mt_m8146b0001_a.mtrl";
    internal const string LeashModelPath = "chara/monster/m8146/obj/body/b0001/model/m8146b0001.mdl";
    internal const string LeashSkeletonPath = "chara/monster/m8146/skeleton/base/b0001/skl_m8146b0001.sklb";
    internal const string CumSkeleton = "skl_m8146b0001_cum.sklb";   // (248 leash bones)

    internal static string FileNameOf(string path) {
        var name = path.Replace('/', '\\');
        var slash = name.LastIndexOf('\\');
        return slash >= 0 ? name[(slash + 1)..] : name;
    }

    // ---- skins: the leash's material, one per skin (the metal: shiny - metalness from the colour table, as gold rings'
    // in [Hanzo] Rings and Nails - on the Dawntrail character shader); each skin its own Penumbra collection
    internal static readonly (string Id, string Name, Vector3 Swatch)[] LeashSkins = {
        ("steel", "Steel", new(0.62f, 0.63f, 0.66f)),
        ("silver", "Silver", new(0.95f, 0.95f, 0.97f)),
        ("gold", "Gold", new(0.878f, 0.482f, 0.103f)),
        ("rosegold", "Rose gold", new(0.90f, 0.50f, 0.40f)),
        ("copper", "Copper", new(0.85f, 0.42f, 0.25f)),
        ("black", "Black", new(0.10f, 0.10f, 0.11f)),
        (LeashSkinClassic, "Default", new(0.30f, 0.30f, 0.32f)),
    };

    // ---- types: the leash's model (each its own .mdl on the same skeleton - LeashFiles/m8146b0001_<type>.mdl)
    internal static readonly (string Id, string Name)[] LeashTypes = {
        (LeashTypeChain, "Chain"),
        ("thin", "Thin chain"),
        ("leather", "Leather"),
        ("retract", "Retractable"),
        ("nipple", "Nipple chain"),
        ("plug", "Plug"),
        ("cuffs", "Handcuffs"),
        ("cockring", "Penis ring"),
    };

    /// <summary>The 18+ ones: asked about on their own, and not offered while 18+ options are out of sight. The handcuffs aren't.</summary>
    internal static bool LewdType(string type) => type is "nipple" or "plug" or "cockring";

    internal static string LeashTypeName(string key) {
        var type = TypePart(key);
        foreach(var (id, name) in LeashTypes) if(id == type) return name;
        return type;
    }

    internal static string LeashSkinName(string id) {
        var skin = SkinPart(id);
        foreach(var (skinId, name, _) in LeashSkins) if(skinId == skin) return name;
        return skin;
    }

    /// <summary>A look's key made sure of: a skin there is (else the classic), its handle colour kept if it reads.</summary>
    internal static string KnownSkin(string? id) {
        if(string.IsNullOrEmpty(id)) return LeashSkinClassic;
        var type = KnownType(TypePart(id));
        var skin = SkinPart(id);
        foreach(var (skinId, _, _) in LeashSkins)
            if(skinId == skin) return LookKey(type, skin, skin == LeashSkinClassic ? null : HandlePart(id));
        return LookKey(type, LeashSkinClassic, null);
    }

    internal static string KnownType(string? type) {
        foreach(var (id, _) in LeashTypes) if(id == type) return id;
        return LeashTypeChain;
    }
}
