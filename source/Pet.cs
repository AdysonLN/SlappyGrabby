using System;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// Minions: kissed. They've no body like ours (no circles, no skin to touch): the lip kiss key, the kiss button or
// /slappy kiss target with it targeted, and you lean - kneel - down to the top of its head. On your screen.
public sealed partial class Plugin {
    // (a minion drawn as a person isn't one any more: kissed on the lips, held, carried like anyone - Humanized.cs)
    internal static unsafe bool IsMinion(nint actor) =>
        actor != 0 && ((GameObjectStruct*)actor)->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Companion && !IsHumanizedPet(actor);

    /// <summary>The top of a minion's head (world): its highest bones, and a little above. (Its model's no human one -
    /// its skeleton read as it is.)</summary>
    internal static unsafe bool MinionTop(nint actor, out Vector3 top) {
        top = default;
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return false;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount < 1) return false;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if(pose == null || pose->Skeleton == null) return false;
        var transform = skeleton->Transform;
        Vector3 rootAt = transform.Position, rootScale = transform.Scale;
        Quaternion rootTurn = transform.Rotation;
        if(!float.IsFinite(rootAt.X) || !(rootScale.Y > 0.001f)) return false;
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        if(count <= 0 || count > 1024) return false;
        var highest = float.MinValue;
        for(var i = 0; i < count; i++) {
            var y = pose->ModelPose[i].Translation.Y;
            if(float.IsFinite(y) && y > highest) highest = y;
        }
        if(highest == float.MinValue) return false;
        var sum = Vector3.Zero;
        var n = 0;
        for(var i = 0; i < count; i++) {
            var t = pose->ModelPose[i].Translation;
            if(!float.IsFinite(t.X) || t.Y < highest - 0.04f) continue;
            sum += new Vector3(t.X, t.Y, t.Z);
            n++;
        }
        if(n == 0) return false;
        top = rootAt + Vector3.Transform(sum / n * rootScale, rootTurn) + Vector3.UnitY * 0.02f * rootScale.Y;
        return float.IsFinite(top.X) && float.IsFinite(top.Y) && float.IsFinite(top.Z);
    }

    // (petting a minion is gone; Interaction.cs still calls this: it goes with that line)
    private static void StopPet() { }
}
