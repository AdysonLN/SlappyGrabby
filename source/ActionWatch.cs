using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Who does what with whom, told when it begins and when it's over. Every frame it's shown all that's going on, and only what's new
/// or gone makes a line: nobody who starts or ends something has to say so here. No game in here: tests/SupportLog.</summary>
/// <param name="say">What it's about, and the line.</param>
internal sealed class ActionWatch(Action<string, string> say) {
    /// <summary>The one running (none: not loaded yet, or unloaded).</summary>
    internal static ActionWatch? Now;

    /// <summary>One thing going on. The same one as long as all of it is the same.</summary>
    internal readonly record struct Doing(string Area, nint Who, nint Whom, int What, int Side);

    private sealed class Seen { internal string Text = string.Empty; internal double Since, Last; internal bool Moment; }

    private const double Gone = 0.3;   // (seconds: what's away for a frame or two isn't over)

    private readonly Dictionary<Doing, Seen> going = new();
    private readonly List<Doing> over = new();
    private double now;

    /// <summary>A frame begins.</summary>
    internal void Begin(double seconds) => now = seconds;

    /// <summary>It's going on this frame.</summary>
    /// <param name="tell">What's said of it, asked for once. Static, with what it needs in <paramref name="about"/>: it's made every frame otherwise.</param>
    /// <param name="moment">Over at once (a slap): its end isn't told.</param>
    internal void See<T>(Doing what, T about, Func<T, Doing, string> tell, bool moment = false) {
        if(going.TryGetValue(what, out var seen)) { seen.Last = now; return; }
        var text = tell(about, what);
        going[what] = new() { Text = text, Since = now, Last = now, Moment = moment };
        say(what.Area, text);
    }

    /// <summary>All of it shown: what wasn't is over.</summary>
    internal void End() {
        foreach(var (what, seen) in going) if(now - seen.Last > Gone) over.Add(what);
        if(over.Count == 0) return;
        foreach(var what in over) {
            var seen = going[what];
            going.Remove(what);
            if(!seen.Moment) say(what.Area, FormattableString.Invariant($"over after {seen.Last - seen.Since:0.0} s: {seen.Text}"));
        }
        over.Clear();
    }

    /// <summary>Turned off or logged out: nothing told of it any more.</summary>
    internal void Forget() => going.Clear();
}
