using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

/// <summary>One of our stand-ins in this frame: found, shown, put somewhere, and what its bones are written with then (StandInBones). Good for
/// this bone update only.</summary>
internal unsafe struct StandInFrame {
    private Skeleton* skeleton;

    /// <summary>What it's known by. 0: there's none yet.</summary>
    internal nint Actor { get; private set; }
    internal hkaPose* Pose { get; private set; }
    /// <summary>It's seen: its model has been checked.</summary>
    internal bool Shown { get; private set; }

    // (once it's been put somewhere)
    internal Vector3 At { get; private set; }
    /// <summary>From the world into its model.</summary>
    internal Quaternion ToModel { get; private set; }
    internal float Scale { get; private set; }

    /// <summary>False: it isn't there yet, or has no bones yet.</summary>
    internal static bool Find(nint actor, out StandInFrame stand, [CallerMemberName] string reader = "") {
        stand = new() { Actor = actor };
        if(actor == 0) return false;
        stand.Pose = MinionPose(actor, out stand.skeleton, reader);
        return stand.Pose != null && stand.skeleton != null;
    }

    private readonly DrawObject* Drawn => ((GameObjectStruct*)Actor)->DrawObject;

    internal void Show(bool ready) {
        Shown = ready;
        var drawn = Drawn;
        if(drawn != null && drawn->IsVisible != ready) drawn->IsVisible = ready;
    }

    /// <summary>See-through by the game's own fade, as a character's close to the camera.</summary>
    internal readonly void Fade(float to) {
        var model = (CharacterBase*)Drawn;
        if(model != null && MathF.Abs(model->GetTransparency() - to) > 0.005f) model->SetTransparency(to);
    }

    /// <summary>Put there, and as big as this for the game: what of it's in sight goes by that.</summary>
    internal void Place(Vector3 at, float size) {
        PlaceStandIn(Actor, skeleton, at, size);
        var root = skeleton->Transform;
        At = root.Position;
        ToModel = Quaternion.Inverse(root.Rotation);
        Scale = MathF.Max(root.Scale.Y, 0.01f);
    }
}
