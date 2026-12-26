using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace GrabbySlappy;

/// <summary>A model of the game's as it's drawn, whoever's it is: a character's, a loose weapon's. Asked each time, nothing kept.</summary>
internal static class DrawnModel {
    internal static unsafe hkaPose* ModelPose(nint model, out Skeleton* skeleton) {
        skeleton = null;
        if(model == 0 || ((SceneObject*)model)->GetObjectType() != ObjectType.CharacterBase) return null;
        skeleton = ((CharacterBase*)model)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount < 1) return null;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        return pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length > 512 ? null : pose;
    }

    /// <summary>Whether a model's shown. Not IsVisible: that asks for a second flag too, which the game takes off a loose one - so it
    /// said no of one that's seen.</summary>
    internal static unsafe bool ModelShown(nint model) => (((DrawObject*)model)->Flags & 1) != 0;
}
