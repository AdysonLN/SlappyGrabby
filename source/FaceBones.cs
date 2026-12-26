using System;
using System.Collections.Generic;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A face's bones by name: which of them are the mouth's, the cheeks' and the rest's, which an expression shows on and which it leaves
// alone. Used by name alone (Globals.cs).
internal static class FaceBones {
    // (left as the animation has them: the eyes' look and the iris, the head and jaw roots)
    private static readonly HashSet<string> FaceKept = new() { "j_kao", "j_ago", "j_f_face", "j_f_eye_l", "j_f_eye_r", "j_f_irisprm_l", "j_f_irisprm_r", "j_f_noanim_ago", "j_f_noanim_eyesize_l", "j_f_noanim_eyesize_r" };

    /// <summary>The face's bones an expression shows on: brows, cheeks, lips.</summary>
    internal static unsafe bool[] FaceTells(hkaPose* pose) {
        var rig = Skeletons.Of(pose);
        if(rig.FaceTells is { } known) return known;
        var bones = pose->Skeleton->Bones;
        var tells = new bool[bones.Length];
        for(var i = 0; i < bones.Length; i++) tells[i] = bones[i].Name.String is { } n && n.StartsWith("j_f_", StringComparison.Ordinal) &&
            (n.Contains("mayu", StringComparison.Ordinal) || n.Contains("miken", StringComparison.Ordinal) || n.Contains("hoho", StringComparison.Ordinal) || n.Contains("lip", StringComparison.Ordinal));
        return rig.FaceTells = tells;
    }

    internal static unsafe bool KeepFaceBone(hkaPose* pose, int index) {
        var rig = Skeletons.Of(pose);
        if(rig.FaceKept is not { } kept) {
            var bones = pose->Skeleton->Bones;
            kept = new bool[bones.Length];
            for(var i = 0; i < bones.Length; i++) kept[i] = bones[i].Name.String is { } n &&
                (FaceKept.Contains(n) || n is "j_face" or "n_faceattach" or "n_faceroot");
            rig.FaceKept = kept;
        }
        return index < kept.Length && kept[index];
    }

    internal static unsafe Dictionary<string, int> FaceBoneIndex(hkaPose* pose) {
        var rig = Skeletons.Of(pose);
        if(rig.FaceNames is { } known) return known;
        var found = new Dictionary<string, int>();
        var bones = pose->Skeleton->Bones;
        for(var i = 0; i < bones.Length; i++) if(bones[i].Name.String is { } name) found[name] = i;
        // The alternate Hrothgar rig names the facial jaw j_jaw and omits the f_ prefix.
        if(!found.ContainsKey("j_f_ago") && found.TryGetValue("j_jaw", out var jaw) && found.ContainsKey("j_bero_01")) {
            found["j_f_ago"] = jaw;
            for(var i = 0; i < bones.Length; i++)
                if(bones[i].Name.String is { } name && name.StartsWith("j_", StringComparison.Ordinal) &&
                   !name.StartsWith("j_f_", StringComparison.Ordinal)) found.TryAdd("j_f_" + name[2..], i);
        }
        return rig.FaceNames = found;
    }

    internal static readonly string[] EyeBones = { "j_f_eye_l", "j_f_eye_r" };

    // (each face's head and eye bones, by its skeleton: looked for once - every name read each frame, for a crowd, is a lot)
    internal static unsafe (int Head, int Left, int Right) EyeBonesIn(hkaSkeleton* skeleton) {
        var rig = Skeletons.Of(skeleton);
        if(rig.EyeBones is { } known) return known;
        var found = (Head: -1, Left: -1, Right: -1);
        var bones = skeleton->Bones;
        for(var i = 0; i < bones.Length; i++)
            switch(bones[i].Name.String) { case "j_kao": found.Head = i; break; case "j_f_eye_l": found.Left = i; break; case "j_f_eye_r": found.Right = i; break; }
        rig.EyeBones = found;
        return found;
    }

    // (an idle face's parts, each with its own strength when unlinked - and, combined, from its own expression)
    internal const int FaceUpper = 1, FaceMouth = 2, FaceCheeks = 4, FaceAll = FaceUpper | FaceMouth | FaceCheeks;

    internal static int FacePartOf(string bone) =>
        IsIdleMouthBone(bone) ? FaceMouth : bone.Contains("hoho", StringComparison.Ordinal) ? FaceCheeks : FaceUpper;

    internal static bool IsIdleMouthBone(string bone) =>
        bone is "j_ago" or "j_f_ago" or "j_f_dago" or "j_f_hagukiup" or "j_f_hagukidn" ||
        bone.Contains("lip",StringComparison.Ordinal) || bone.StartsWith("j_f_bero",StringComparison.Ordinal);

    internal static HashSet<string> MouthBoneSet() {
        var set = new HashSet<string> { "j_ago", "j_f_ago", "j_f_dago", "j_f_bero_01", "j_f_bero_02", "j_f_bero_03", "j_f_hagukiup", "j_f_hagukidn" };
        foreach(var row in MouthShape) set.Add(row.Bone);
        return set;
    }

    internal static readonly (string Bone, float Share)[] TongueLiftShares = { ("j_f_bero_01", 0.6f), ("j_f_bero_02", 0.3f), ("j_f_bero_03", 0.1f) };

    /// <summary>The lip bones spread for a female Au Ra's tongue out: the corners most, the middle of the lips less.</summary>
    internal static readonly (string Bone, float Part)[] AuRaMouthWiden = {
        ("j_f_uslip", .16f), ("j_f_dslip", .16f),
        ("j_f_umlip_02", .11f), ("j_f_dmlip_02", .11f),
        ("j_f_umlip_01", .07f), ("j_f_dmlip_01", .07f),
    };

    internal static unsafe bool DrawnAuRaFemale(nint actor) {
        if(actor == 0) return false;
        var character = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor;
        var draw = character->GameObject.DrawObject;
        if(draw != null && draw->Object.GetObjectType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) {
            var characterBase = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw;
            if(characterBase->GetModelType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase.ModelType.Human) return false;
            var human = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)characterBase;
            return human->Customize.Race == 6 && human->Customize.Sex == 1;
        }
        return character->DrawData.CustomizeData.Race == 6 && character->DrawData.CustomizeData.Sex == 1;
    }
}

internal sealed partial class Rig {
    internal (int Head, int Left, int Right)? EyeBones;
    internal bool[]? FaceKept, FaceTells;
    internal Dictionary<string, int>? FaceNames;                            // (FaceBoneIndex)
}
