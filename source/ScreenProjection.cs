using System.Numerics;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;

namespace GrabbySlappy;

// use the same camera and viewport as Dalamud, sampled once for a batch of points
internal readonly record struct ScreenProjection(Matrix4x4 Matrix, Vector2 Origin, Vector2 HalfSize) {
    public static unsafe bool TryGet(out ScreenProjection projection) {
        projection = default;
        var control = Control.Instance();
        var device = Device.Instance();
        if(control == null || device == null || device->Width == 0 || device->Height == 0) return false;
        projection = new ScreenProjection(control->ViewProjectionMatrix, ImGuiHelpers.MainViewport.Pos,
            new Vector2(device->Width, device->Height) * 0.5f);
        return true;
    }

    public bool TryProject(Vector3 world, out Vector2 screen) {
        if(!TryProject(world, out screen, out _)) return false;
        var offset = screen - Origin;
        return offset.X > 0f && offset.X < HalfSize.X * 2f && offset.Y > 0f && offset.Y < HalfSize.Y * 2f;
    }

    public bool TryProject(Vector3 world, out Vector2 screen, out float inverseDepth) {
        var clip = Vector4.Transform(new Vector4(world, 1f), Matrix);
        screen = default;
        inverseDepth = 0;
        if(!(clip.W > float.Epsilon)) return false;
        inverseDepth = 1f / clip.W;
        screen = Origin + HalfSize * (new Vector2(clip.X, -clip.Y) * inverseDepth + Vector2.One);
        return float.IsFinite(screen.X) && float.IsFinite(screen.Y);
    }
}
