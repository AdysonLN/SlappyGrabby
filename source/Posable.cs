using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

/// <summary>What one poses a prop by, whichever it's drawn with: a loose weapon's model or a stand-in's. (PropModels gives it out: asked for in each
/// frame anew, the game takes them.)</summary>
/// <param name="model">What it's drawn with. 0: nothing yet.</param>
/// <param name="standIn">The stand-in there is for it. 0: none. (It can be there still when a loose model already is.)</param>
internal readonly unsafe struct Posable(nint model, nint standIn = 0) {
    internal nint Model => model;
    internal bool There => model != 0;

    /// <summary>Null: it has none, or isn't there.</summary>
    internal hkaPose* Pose(out Skeleton* skeleton) => ModelPose(model, out skeleton);

    /// <summary>The model itself, with its materials. Null: not there, or something else.</summary>
    internal CharacterBase* Body => model != 0 && ((DrawObject*)model)->Object.GetObjectType() == ObjectType.CharacterBase ? (CharacterBase*)model : null;

    internal void Show(bool shown) => ((DrawObject*)model)->IsVisible = shown;

    /// <summary>It's where it's to be, in this frame. A loose model that's never told so isn't seen.</summary>
    internal void Posed() => LooseModels.LoosePosed(model);

    /// <summary>Put there, and as big as this for the game: what of it's in sight goes by that. Its bones are put after it.</summary>
    internal void Place(Skeleton* skeleton, Vector3 at, float size) {
        var drawn = standIn == 0 ? null : ((GameObjectStruct*)standIn)->DrawObject;
        if((nint)drawn == model) { PlaceStandIn(standIn, skeleton, at, size); return; }
        // (a stand-in that's on its way out: not both of them)
        if(drawn != null) drawn->IsVisible = false;
        LooseModels.PlaceModel(model, skeleton, at, size);
        Posed();
    }
}
