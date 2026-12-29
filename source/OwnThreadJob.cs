using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;

namespace GrabbySlappy;

/// <summary>One thing made on a thread of its own, taken by whoever asks once it's there: Aftertouch's LatestJob, but not in line behind what every
/// other plugin has queued in the thread pool. That line can be half a minute long, and a firework's over in eight seconds. For what's made rarely.
/// By one thread at a time. No game in here (tests/OverlayGate).</summary>
/// <param name="name">What it's called where it's waited for.</param>
/// <param name="letGo">One nobody takes any more.</param>
internal sealed class OwnThreadJob<T>(string name, Action<T> letGo) where T : class {
    private Task<T>? job;
    private bool unwanted;

    /// <summary>It's being made, or hasn't been taken yet.</summary>
    internal bool Busy => job != null;
    /// <summary>It's done, or couldn't be: there to be taken.</summary>
    internal bool Done => job is { IsCompleted: true };

    /// <summary>False, and not begun: one's busy.</summary>
    internal bool TryStart(Func<T> work) {
        if(job != null) return false;
        unwanted = false;
        job = Background.Alone(name, work);
        return true;
    }

    /// <summary>Taken, if it's done. What its making threw is thrown here, once: the next can be begun.</summary>
    internal bool TryTake([NotNullWhen(true)] out T? made) {
        made = null;
        if(job is not { IsCompleted: true } done) return false;
        if(unwanted) { Drop(done); return false; }
        job = null;
        made = done.GetAwaiter().GetResult();
        return true;
    }

    /// <summary>What's being made now isn't wanted any more. It's still made to its end, and let go of.</summary>
    internal void Invalidate() => unwanted = job != null;

    /// <summary>Waited for, and let go of. False: not done by then.</summary>
    internal bool Drain(TimeSpan most) {
        if(job is not { } last) return true;
        if(Task.WaitAny([last], most) < 0) return false;
        Drop(last);
        return true;
    }

    private void Drop(Task<T> done) {
        job = null;
        if(done.IsCompletedSuccessfully) letGo(done.Result);
        else _ = done.Exception;   // (seen)
    }
}
