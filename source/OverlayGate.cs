using System;
using System.Threading;

namespace GrabbySlappy;

/// <summary>What wants to be in the game's picture. Preview: a ghost (its own setting's asked by who shows it). Effect: smoke, pours, the drunk
/// screen. Look: nothing drawn, what's under the mouse read off the scene's depth - part of the previews: with both off, the game's collision does.</summary>
internal enum PictureFor { Preview, Effect, Look }

/// <summary>The one gate for drawing in the game's picture: whether it may be now, and what went wrong with it. Trouble turns it off till the
/// plugin's next start (or "Try again"), never a setting. No game in here: tests/OverlayGate.</summary>
internal sealed class OverlayGate {
    internal enum Answer { Yes, Loading, SettingOff, SessionOff, PreviewsOff, Resting }

    internal const int TroublesMost = 4;              // (so many one after another, none drawn between: off)
    internal const long RestFor = 5000;               // (ms, after each)
    internal const long OneRowFor = 10 * 60 * 1000;   // (ms: one longer ago than this isn't part of the same row - smoke alone never tells of a good one)

    private volatile string? off;
    private string? problem;                          // (from the graphics hook, for the UI to take)
    private long restsTill, troubleAt;                // (these and troubles: the UI's only)
    private int troubles;

    /// <summary>What was drawn on its own and failed there: left out for a while, then tried again.</summary>
    internal readonly Rest Looks = new(), Smoke = new(), Screen = new(); internal Rest Sky { get; } = new();

    /// <summary>Why it's off till the next start. Null: it isn't.</summary>
    internal string? Off => off;
    internal int Troubles => troubles;

    /// <summary>May it be drawn (or looked) now.</summary>
    /// <param name="who">What for.</param>
    /// <param name="loaded">The plugin's whole.</param>
    /// <param name="setting">Drawing in the picture is on.</param>
    /// <param name="previews">One of the two hand previews is on.</param>
    /// <param name="now">ms.</param>
    internal Answer Ask(PictureFor who, bool loaded, bool setting, bool previews, long now) =>
        !loaded ? Answer.Loading :
        !setting ? Answer.SettingOff :
        off != null ? Answer.SessionOff :
        who == PictureFor.Look && !previews ? Answer.PreviewsOff :
        Rests(now) ? Answer.Resting : Answer.Yes;

    internal bool Rests(long now) => now < restsTill;
    internal void RestTill(long till) => restsTill = till;

    /// <summary>It couldn't be drawn, and why. True: that turned it off. forGood: something that won't change by waiting.</summary>
    internal bool Trouble(string why, long now, bool forGood = false) {
        if(troubles > 0 && now - troubleAt > OneRowFor) troubles = 0;
        (troubleAt, restsTill) = (now, now + RestFor);
        troubles++;
        if(off != null || !forGood && troubles < TroublesMost) return false;
        TurnOff(why);
        return true;
    }

    /// <summary>One was drawn: what went wrong before isn't counted on.</summary>
    internal void Drawn() => troubles = 0;

    internal void TurnOff(string why) => off = why;

    /// <summary>The last game went down while we drew in it: off for this one, and on again the next time.</summary>
    internal const string Crashed = "the game closed while Slappy was drawing in it, or had just begun to.";
    internal bool AfterCrash => off == Crashed;

    internal void TryAgain() {
        (troubles, restsTill) = (0, 0);
        Interlocked.Exchange(ref problem, null);
        off = null;
    }

    /// <summary>(The graphics hook) what went wrong there. Ended as a sentence: it's shown among others.</summary>
    internal void Report(string what) => Volatile.Write(ref problem, what.TrimEnd('.') + ".");
    internal string? TakeProblem() => Interlocked.Exchange(ref problem, null);

    /// <summary>Left out for a while after it failed. Any thread.</summary>
    internal sealed class Rest {
        internal const long For = 30_000;   // (ms)
        private long till;
        private int times;
        /// <summary>How often it's failed.</summary>
        internal int Times => Volatile.Read(ref times);
        internal bool On(long now) => now < Volatile.Read(ref till);
        internal void Start(long now) {
            Volatile.Write(ref till, now + For);
            Interlocked.Increment(ref times);
        }
    }

    /// <summary>New drawing, not proven yet: a graphics driver may go down some frames after the call that did it. Marked (in the crash note) till
    /// so many frames went by with none of ours failing. Any thread.</summary>
    internal sealed class Proving {
        internal const int Frames = 300;
        private readonly Action<bool> mark;
        private int left;
        internal Proving(Action<bool> mark) => this.mark = mark;

        internal void Begin() {
            lock(mark) {
                mark(true);
                Volatile.Write(ref left, Frames);
            }
        }

        /// <summary>The game's next picture.</summary>
        internal void Frame() {
            if(Volatile.Read(ref left) == 0) return;
            lock(mark) if(left > 0 && --left == 0) mark(false);
        }

        /// <summary>(It couldn't even be put in place) nothing to prove.</summary>
        internal void End() {
            lock(mark) {
                left = 0;
                mark(false);
            }
        }
    }
}
