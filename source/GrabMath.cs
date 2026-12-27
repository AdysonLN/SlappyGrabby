using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Helper math for grab strength scaling, world-to-model transforms, left/right zone sides, and paired zones.</summary>
internal static class GrabMath {
    // the strength slider's 100% is 2x the parts' own push (it used to be the 200% setting)
    internal static float Strength(Settings config) => config.Strength * 2f;

    /// <summary>From world space into the character's model space (for a direction or a move).</summary>
    internal static Vector3 ToModel(Vector3 world, Target t) =>
        Vector3.Transform(world, Quaternion.Inverse(t.RootRotation)) / new Vector3(
            MathF.Max(t.RootScale.X, 0.01f), MathF.Max(t.RootScale.Y, 0.01f), MathF.Max(t.RootScale.Z, 0.01f));

    /// <summary>A part's side: 0 left, 1 right, -1 neither.</summary>
    internal static int SideOf(int zone) {
        var bone = ZoneDef.All[zone].Bone;
        return bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
    }

    internal static int PartnerZone(int zone) {
        var def = ZoneDef.All[zone];
        if(def.Kind is ZoneKind.Belly or ZoneKind.Penis) return -1;
        for(var i = 0; i < ZoneDef.All.Length; i++) if(i != zone && ZoneDef.All[i].Kind == def.Kind) return i;
        return -1;
    }
}
