using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Common.Math;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

namespace GrabbySlappy;

// Whether a model's drawn at all goes by a round the game keeps for each: where it is, how far it reaches. Worked out before our bone update, looked at after it - what we've put somewhere else in between is still
// looked for where it was, and gone whenever the camera looks the other way. Telling the game to look again changes nothing, it only reads that round once more: the round itself has to be ours.
internal static class Sights {
    internal const int SightAt = 0x1E0, SightSlot = 0x80; private static bool sightLost;   // (where a model has it, and its place in the game's list of them)

    /// <summary>In sight from here on whenever any of this round is. was: the round it had. False: not known where this game keeps it, nothing's changed.</summary>
    internal static unsafe bool SightRound(nint model, Vector3 at, float reach, out Vector4 was) {
        was = default; if(sightLost || model == 0 || *(nint*)(model + SightSlot) == 0 || !float.IsFinite(at.LengthSquared() + reach)) return false; var draw = Model(model); var told = default(SphereBounds); draw->ComputeSphereBounds(&told);
        // (the game's own answer has to be what's lying there: after a patch it may be somewhere else)
        var mine = (Vector4*)(model + SightAt); was = *mine; if(*(Vector4*)&told != was) { sightLost = true; Log?.Warning("[sight] the round a model's looked for by isn't where it was: left alone"); return false; }
        var put = new Vector4(at, reach); if(put != was) { *mine = put; draw->UpdateCulling(); } return true;
    }
    /// <summary>As it was, if it's still ours.</summary>
    internal static unsafe void SightBack(nint model, Vector4 put, Vector4 was) { if(sightLost || *(nint*)(model + SightSlot) == 0) return; var mine = (Vector4*)(model + SightAt); if(*mine != put) return; *mine = was; Model(model)->UpdateCulling(); }
    private static unsafe DrawObject* Model(nint at) => (DrawObject*)at;

    // (whether it drew one can't be read back afterwards: the game empties its list of them again for every few views it draws, and what's left at the end is some other view's)
}
