using System.Collections.Generic;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// A bone posed over what the game has there, each frame anew: a mouth, a throat, a hole, the clit. The game doesn't pose
// everybody in each frame (far away, paused). What's still there from us isn't posed on top of then, but from where the game
// had it. What we wrote is noted for that, and how it was drawn: another plugin may have changed it after us (Customize+).
internal static unsafe class PosedBones {
    private static readonly WrittenOn<(hkQsTransformf Base, hkQsTransformf Result)> written = new();
    private static readonly WrittenOn<hkQsTransformf> drawn = new();
    // (each written this frame: how it's drawn is taken once the frame's rendered)
    private static readonly HashSet<(nint Pose, int Bone)> writtenNow = new();

    /// <summary>A bone as the game had it last, without what we wrote. Only asked: nothing's changed. False: there's none.</summary>
    internal static bool Start(hkaPose* pose, int index, out hkQsTransformf start) {
        if(!PeekModel(pose, index, out start)) return false;
        // (...or still as drawn: not posed again, but changed after us - Customize+: taken as new, its change went on twice)
        if(written.TryGetValue(pose, index, out var was) && (SameBone(start, was.Result) || drawn.TryGetValue(pose, index, out var shown) && Near(start, shown))) start = was.Base;
        return true;
    }

    /// <summary>...and put back there, to be posed from that.</summary>
    internal static bool PutBack(hkaPose* pose, int index, out hkQsTransformf start) {
        start = default;
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null || !Start(pose, index, out start)) return false;
        drawn.Remove(pose, index, out _);
        *bone = start;
        return true;
    }

    internal static void Write(hkaPose* pose, int index, hkQsTransformf start, hkQsTransformf result) {
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null || !float.IsFinite(result.Translation.X) || !float.IsFinite(result.Rotation.W)) return;
        *bone = result;
        written[pose, index] = (start, result);
        writtenNow.Add(((nint)pose, index));
    }

    /// <summary>What we wrote there, if it's what's drawn now. (UI)</summary>
    internal static bool Shown(hkaPose* pose, int index, out hkQsTransformf start, out hkQsTransformf result) {
        (start, result) = (default, default);
        if(!PeekModel(pose, index, out var now) || !drawn.TryGetValue(pose, index, out var shown) || !SameBone(now, shown) || !written.TryGetValue(pose, index, out var ours)) return false;
        (start, result) = ours;
        return true;
    }

    /// <summary>(Render, after the game's own - every plugin done with the bones.) Those we wrote this frame, as they're drawn.</summary>
    internal static void Drawn() {
        foreach(var (p, bone) in writtenNow) {
            var pose = (hkaPose*)p;
            if(PeekModel(pose, bone, out var now)) drawn[pose, bone] = now;
        }
        writtenNow.Clear();
    }
    internal static void ForgetDrawn() => writtenNow.Clear();   // (it failed: these poses may be gone by the next frame)
}
