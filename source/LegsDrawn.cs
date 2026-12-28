using System.Numerics;

namespace GrabbySlappy;

/// <summary>Posed legs: each bone as we left it at the very end of the bone update, and as it was drawn after that (Customize+ & co). Kept apart from
/// Body.Pre: a hand on someone (or a leash on their skin) takes that again halfway through the next frame, before the legs are posed - still standing. Put
/// right by that, someone on their knees went up 12 cm as soon as a hand was on them. No game in here (tests/LegsDrawn).</summary>
internal sealed class LegsDrawn {
    private Matrix4x4[] left = [];
    private Matrix4x4[]? drawn;
    private int leftFrame = -10, drawnFrame = -10;

    /// <summary>(The bone update, last) copied: what they're in is written over.</summary>
    internal void Left(Matrix4x4[] bones, int frame) {
        if(left.Length != bones.Length) left = new Matrix4x4[bones.Length];
        bones.CopyTo(left, 0);
        leftFrame = frame;
    }

    /// <summary>(UI) as drawn, after they were last left.</summary>
    internal void Drawn(Matrix4x4[] bones) { drawn = bones; drawnFrame = leftFrame; }

    /// <summary>Another body: nothing's known of it yet.</summary>
    internal void Forget() { drawn = null; leftFrame = drawnFrame = -10; }

    /// <summary>Both are that frame's.</summary>
    internal bool Known(int frame) => leftFrame == frame && drawnFrame == frame;

    internal bool Has(int bone) => bone >= 0 && bone < left.Length && drawn?.Length == left.Length;
    internal Vector3 LeftAt(int bone) => left[bone].Translation;
    internal Vector3 DrawnAt(int bone) => drawn![bone].Translation;

    /// <summary>How much higher it's drawn than it was left (model, m) - below 0: lower.</summary>
    internal float Up(int bone) => drawn![bone].M42 - left[bone].M42;
}
