using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Told of each body as something of ours first asks for its pose in this bone update: before any of its bones is moved, and never of
/// those nothing asks for - most, in a crowd. Whatever moves a bone has the pose from Skeletons.Pose first. The bone update's own thread only.
/// No game in here: tests/Garbage.</summary>
internal static class FirstTouch {
    private static readonly HashSet<nint> touched = new();
    private static Action<nint>? told;
    private static int thread;
    private static nint last;                                       // (mostly the same one is asked for again)

    /// <summary>From now till End.</summary>
    internal static void Begin(Action<nint> tell) {
        touched.Clear();
        (last, thread, told) = (0, Environment.CurrentManagedThreadId, tell);
    }

    internal static void End() => told = null;

    /// <summary>This one's pose is asked for. (What's told may ask for it too.)</summary>
    internal static void Of(nint actor) {
        if(told is not { } tell || actor == last || Environment.CurrentManagedThreadId != thread) return;
        last = actor;
        if(touched.Add(actor)) tell(actor);
    }
}
