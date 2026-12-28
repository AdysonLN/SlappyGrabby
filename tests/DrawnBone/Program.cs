using System;
using System.Numerics;

namespace GrabbySlappy.Tests;

// Where a bone is said to be drawn: the four ways it's told, and a head hidden in first person for a while, frame by frame.
internal static class Program {
    private static int failed;

    private static int Main() {
        Ways();
        HeadHidden();
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool good) {
        if(!good) failed++;
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}");
    }

    private static Matrix4x4 Bone(Vector3 at, float turn, float size) =>
        Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationX(turn) * Matrix4x4.CreateTranslation(at);
    private static Matrix4x4 Undo(Matrix4x4 m) => Matrix4x4.Invert(m, out var undo) ? undo : throw new InvalidOperationException();
    private static float Off(Matrix4x4 a, Matrix4x4 b) {
        var most = 0f;
        for(var r = 0; r < 4; r++) for(var c = 0; c < 4; c++) most = MathF.Max(most, MathF.Abs(a[r, c] - b[r, c]));
        return most;
    }

    private static void Ways() {
        // (a belly made half as big again by Customize+, and the body moved since it was measured)
        var custom = Matrix4x4.CreateScale(1.5f);
        var before = Bone(new(0, 1f, 0.1f), 0.2f, 1f);
        var posed = Bone(new(0.3f, 0.7f, 0.4f), 1.1f, 1f);
        var change = custom * before * Undo(before);
        var delta = Undo(before) * custom * before;
        Check("its own change: right where it's drawn, however the body moved", Off(DrawnBone.Now(posed, false, change, delta), custom * posed) < 1e-4f);
        Check("only the model's change known: that", Off(DrawnBone.Now(posed, false, null, delta), posed * delta) < 1e-6f);
        Check("...right as long as the body stays", Off(DrawnBone.Now(before, false, null, delta), custom * before) < 1e-4f);
        Check("nothing known: as posed", DrawnBone.Now(posed, false, null, null) == posed);
        Check("hidden: as posed, neither of the two", DrawnBone.Now(posed, true, change, delta) == posed && DrawnBone.Now(posed, true, null, delta) == posed);
    }

    /// <summary>One bone of the head over some frames, as the bone update (hits, then the head hidden, then the bones taken) and the
    /// UI after it (compared) have it. Customize+ makes it 1.2 as big.</summary>
    private static void HeadHidden() {
        const int wait = 5;
        var custom = Matrix4x4.CreateScale(1.2f);
        var (changed, hidden) = (-10, -20);
        Matrix4x4 change = default, before = default;
        float worstHidden = 0f, worstAfter = 0f, worstShown = 0f;
        var again = -1;
        for(var frame = 0; frame < 40; frame++) {
            var isHidden = frame is >= 10 and < 20;
            var posed = Bone(new(0.01f * frame, 1.6f, 0.02f * frame), 0.03f * frame, 1f);
            // the hits
            var not = DrawnBone.WasHidden(hidden, changed);
            var hit = DrawnBone.Now(posed, not, frame - changed <= wait ? change : null, null);
            if(frame is >= 11 and <= 20) worstHidden = MathF.Max(worstHidden, Off(hit, posed));
            if(frame > 20) { worstAfter = MathF.Max(worstAfter, Off(hit, custom * posed)); if(again < 0) again = frame; }
            if(frame is >= 1 and <= 10) worstShown = MathF.Max(worstShown, Off(hit, custom * posed));
            // hidden: a hundredth as big, 20 cm down
            var left = isHidden ? Matrix4x4.CreateScale(0.01f) * posed * Matrix4x4.CreateTranslation(0, -0.2f, 0) : posed;
            before = left;
            if(isHidden) hidden = frame;
            // the UI: compared with how it's drawn - with the UI missing it for two frames in between
            if(frame is 14 or 15) continue;
            // (moved by Customize+ in its parent's space: on a bone a hundredth as big that's far in its own)
            var drawn = custom * left * Matrix4x4.CreateTranslation(0, isHidden ? 0.03f : 0f, 0);
            change = DrawnBone.Eased(change, drawn * Undo(before), frame - changed <= wait, DrawnBone.WasHidden(hidden, changed));
            changed = frame;
        }
        Check($"shown: with Customize+ on it ({worstShown:0.0000})", worstShown < 1e-3f);
        Check($"hidden: as posed all the while, the frame after too ({worstHidden:0.0000})", worstHidden == 0f);
        Check($"shown again: Customize+ at once, nothing left of the hidden one ({worstAfter:0.0000})", worstAfter < 1e-3f && again == 21);
        Check("the hidden one's measure is one that would be far off", Off(drawnFar(), Matrix4x4.Identity) > 1f);

        static Matrix4x4 drawnFar() {
            var left = Bone(new(0, 1.4f, 0), 0f, 0.01f);
            return left * Matrix4x4.CreateTranslation(0, 0.03f, 0) * Undo(left);
        }
        Check("never measured: not hidden", !DrawnBone.WasHidden(-20, -10));
        Check("a measure too old isn't eased out of", DrawnBone.Eased(custom, Matrix4x4.Identity, false, false) == Matrix4x4.Identity);
        Check("a recent one is", Off(DrawnBone.Eased(custom, Matrix4x4.Identity, true, false), Matrix4x4.CreateScale(1.1f)) < 1e-6f);
    }
}
