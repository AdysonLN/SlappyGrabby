using System;
using Camera = FFXIVClientStructs.FFXIV.Client.Game.Camera;

namespace GrabbySlappy;

/// <summary>The game's camera while one of the games turns it its own way, and what it was before: put back as it's done with.</summary>
// (the phone's is CameraHold: one distance, held against camera plugins. A game moves the limits themselves, every frame, and does the rest itself)
internal sealed unsafe class BorrowedCamera {
    private nint camera;
    private volatile bool held;            // (asked where the game works out its camera as well)
    private float minWas, maxWas, distanceWas, yawWas, pitchWas, lowWas, highWas;

    internal bool Held => held;
    internal bool Is(nint which) => held && which == camera;

    /// <summary>Every frame: it's that one from here. True: it's only now taken.</summary>
    internal bool Take(Camera* from) {
        if(Is((nint)from)) return false;
        Back();
        (minWas, maxWas, distanceWas) = (from->MinDistance, from->MaxDistance, from->Distance);
        (yawWas, pitchWas, lowWas, highWas) = (from->DirH, from->DirV, from->DirVMin, from->DirVMax);
        (camera, held) = ((nint)from, true);
        return true;
    }

    /// <summary>As it was before. The camera it was, for what else was changed on it. Null: none was held, or the game hasn't got it any more.</summary>
    internal Camera* Back() {
        if(!held) return null;
        held = false;
        if(!IsOne(camera)) return null;    // (gone with a loading screen or a logout: that's somebody else's memory by now)
        var its = (Camera*)camera;
        (its->DirVMin, its->DirVMax, its->MinDistance, its->MaxDistance) = (lowWas, highWas, minWas, maxWas);
        its->Distance = its->InterpDistance = Math.Clamp(distanceWas, minWas, MathF.Max(minWas, maxWas));
        (its->DirH, its->DirV) = (yawWas, Math.Clamp(pitchWas, lowWas, MathF.Max(lowWas, highWas)));
        return its;
    }

    /// <summary>Turned round by that much more.</summary>
    internal void Turn(float by) { if(held && IsOne(camera)) ((Camera*)camera)->DirH = WrapPi(((Camera*)camera)->DirH + by); }
}
