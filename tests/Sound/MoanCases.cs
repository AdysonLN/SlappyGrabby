using System;
using System.Collections.Generic;
using System.Linq;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>When somebody moans (source/MoanVoice.cs), on a clock put on by hand and with dice that fall the same each time.</summary>
internal static class MoanCases {
    private const double Frame = 1 / 60.0, Clip = .5;

    /// <summary>One voice through some seconds, sixty times each: when it began a take, and how far gone it was then and at the end.</summary>
    private sealed class Heard(int seed) {
        internal readonly Random Dice = new(seed);
        internal readonly List<(double At, float Take)> Said = new();
        internal MoanVoice Voice = null!;
        internal double Now;
        internal Heard For(double seconds, float pace = 1, float stroke = 0, float hits = 0, float rate = .5f) {
            Voice ??= new(Now, Dice);
            var next = Now;
            for(var until = Now + seconds; Now < until; Now += Frame) {
                if(hits > 0 && Now >= next) { Voice.Impact(Now, 1, 2f, .5f); next += 1 / hits; }
                if(!Voice.Due(Now, rate, pace, stroke, Dice)) continue;
                Said.Add((Now, Voice.TakeEnergy));
                Voice.Started(Said.Count, Now, Clip, rate, pace, Dice);
            }
            return this;
        }
    }
    /// <summary>Forty of them, each with its own dice.</summary>
    private static List<Heard> Forty(Func<Heard, Heard> what) => Enumerable.Range(1, 40).Select(seed => what(new Heard(seed))).ToList();

    internal static void Run() {
        // ---- what it goes by
        var left = Forty(r => r.For(30));
        var worked = Forty(r => r.For(30, hits: 2));
        Check("left alone: a breath now and then, calm", left.All(r => r.Said.Count is >= 2 and <= 14 && r.Voice.Energy < .01f), string.Join(" ", left.Select(r => r.Said.Count)));
        Check("two thrusts a second: more of them, further gone", worked.Average(r => r.Said.Count) > 1.5 * left.Average(r => r.Said.Count) && worked.All(r => r.Voice.Energy > .3f), worked.Average(r => r.Said.Count));
        Check("...never over the one before", worked.All(r => r.Said.Zip(r.Said.Skip(1)).All(s => s.Second.At - s.First.At >= Clip)));
        var calmed = Forty(r => r.For(15, hits: 2).For(8));
        Check("...calm again after", calmed.All(r => r.Voice.Energy < .05f), calmed.Max(r => r.Voice.Energy));
        var stroked = Forty(r => r.For(20, stroke: 200));
        Check("a hand on them, without an impact: gone by how fast it is", stroked.All(r => r.Voice.Energy is > .2f and < .4f), stroked.Average(r => r.Voice.Energy));

        // ---- the pace of a climax
        var before = Forty(r => r.For(10, pace: 2.2f));
        Check("about to come: far gone, and more often", before.All(r => r.Voice.Energy > .9f) && before.Average(r => r.Said.Count) > 2 * left.Average(r => r.Said.Count) / 3, before.Average(r => r.Said.Count));
        var resting = Forty(r => r.For(10, hits: 2, pace: .35f));
        Check("resting: calm, whatever's done", resting.All(r => r.Voice.Energy < .3f), resting.Max(r => r.Voice.Energy));

        // ---- the peak
        // (as often as it goes: a moan on each beat there's room for)
        List<Heard> Come(bool receiver, Action<Heard>? also = null) => Forty(r => {
            r.For(1, rate: 2);
            r.Said.Clear();
            r.Voice.Peak(r.Now, receiver);
            also?.Invoke(r);
            var from = r.Now;
            r.For(receiver ? ReceiverBuild + ReceiverPeak : ClimaxLength, rate: 2);
            for(var i = 0; i < r.Said.Count; i++) r.Said[i] = (r.Said[i].At - from, r.Said[i].Take);
            return r;
        });
        // (on a beat: from as it is till the wait for one before it is over)
        static bool On(IEnumerable<double> beats, double at) => beats.Any(b => at >= b && at - b < .25 + .32 + Frame);
        var throbs = Come(false);
        var waves = Come(true);
        Check("a shaft's: on its throbs", throbs.All(r => r.Said.Count is >= 3 and <= 6 && r.Said.All(s => On(ClimaxPulses, s.At))), string.Join(" ", throbs[0].Said));
        Check("a body's: on its waves, once it's built", waves.All(r => r.Said.Count is >= 3 and <= 8 && r.Said.All(s => s.At >= ReceiverBuild && On(ReceiverWaves.Select(w => w + ReceiverBuild), s.At))), string.Join(" ", waves[0].Said));
        Check("...the first one strongest", throbs.Concat(waves).All(r => r.Said[0].Take >= r.Said[^1].Take && r.Said[0].Take > .9f));
        Check("...all the way gone", waves.All(r => r.Voice.Energy > .95f));
        Check("both at once: as a body comes", Come(false, r => r.Voice.Peak(r.Now, true)).All(r => r.Said.All(s => s.At >= ReceiverBuild)));
        Check("...said the other way round: too", Come(true, r => r.Voice.Peak(r.Now, false)).All(r => r.Said.All(s => s.At >= ReceiverBuild)));
        Check("told twice: once", Come(false, r => { r.Voice.Peak(r.Now, false); r.Voice.Peak(r.Now, false); }).Zip(throbs).All(r => r.First.Said.SequenceEqual(r.Second.Said)));
        var late = Forty(r => {
            r.For(1);
            r.Voice.Started(1, r.Now, 60, 2, 1, r.Dice);
            r.Said.Clear();
            r.Voice.Peak(r.Now, false);
            return r.For(ClimaxLength, rate: 2);
        });
        Check("something still being heard: not talked over", late.All(r => r.Said.Count == 0));

        // ---- together
        var (one, other) = (new Heard(1).For(1), new Heard(2).For(1));
        var voices = new Dictionary<nint, MoanVoice> { [1] = one.Voice, [2] = other.Voice };
        var now = 2.0;
        one.Voice.Started(1, now, Clip, 1, 1, one.Dice);
        Check("two who've nothing to do with each other: at once, if it falls so", !other.Voice.Stagger(2, now + .01, voices, [], other.Dice));
        Check("...two of one sequence: the second waits", other.Voice.Stagger(2, now + .01, voices, [1, 2], other.Dice));
        Check("...not for long", !other.Voice.Stagger(2, now + .3, voices, [1, 2], other.Dice));
        (one, other) = (new Heard(1).For(1), new Heard(2).For(1));
        voices = new() { [1] = one.Voice, [2] = other.Voice };
        other.Voice.Impact(now, 1, 1, .5f);
        one.Voice.Started(1, now, Clip, 1, 1, one.Dice);
        Check("...two of whom one has the other: too", other.Voice.Stagger(2, now + .01, voices, [], other.Dice));
        other.Voice.Impact(now, 1, float.NaN, .5f);
        Check("an impact that's no number: none", other.For(1).Voice.Energy is >= 0 and <= 1);
    }
}
