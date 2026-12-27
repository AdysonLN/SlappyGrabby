namespace GrabbySlappy;

public sealed partial class Plugin {
    /// <summary>The two points as last drawn. The first time a pair's asked about: not yet - from the next frame on.</summary>
    private (bool Ok, float Fx, float Fy, float Fz, float Tx, float Ty, float Tz) IpcAlignPoints(int doerIndex, int otherIndex, int action) {
        if(!IpcGposeReady || !IpcActionOk(action)) return default;
        var doer = IpcGposeActor(doerIndex);
        var other = IpcGposeActor(otherIndex);
        if(sceneAligns.LinkPoints(doer, other, action) is not { } seen) return default;
        return (true, seen.From.X, seen.From.Y, seen.From.Z, seen.To.X, seen.To.Y, seen.To.Z);
    }
}
