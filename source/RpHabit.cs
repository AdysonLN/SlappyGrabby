using System;
using SlappyProps;

namespace GrabbySlappy;

// When the next puff comes, left to itself. Nobody smokes by a clock: a few quick ones one after another, then it's held and forgotten about,
// remembered with a long one. Close together right after it's lit, further and further apart towards its end. And everyone a little their own way:
// each one that's started gets a habit of its own.
internal sealed class RpHabit {
    /// <summary>One kind's (seconds). Easy: from one to the next, and up to so much more; Rests: forgotten about for a while, and how often that is; Runs: how
    /// often a few come together, Most: how many more at most.</summary>
    private readonly record struct Pace(float Easy, float EasyMore, float Rest, float RestMore, float Runs, float Rests, int Most, int Ash);
    private static readonly Pace
        Cigarette = new(1.8f, 6.8f, 13, 17, .40f, .22f, 3, 4), Joint = new(3.0f, 8.5f, 14, 18, .30f, .20f, 2, 5), Cigar = new(4.5f, 10, 16, 22, .16f, .24f, 1, 8),
        Vape = new(1.5f, 6.5f, 15, 24, .46f, .22f, 4, 0), Hookah = new(2.6f, 8, 13, 17, .28f, .18f, 2, 0), Glass = new(12, 20, 28, 36, .08f, .32f, 1, 0);
    private static Pace Of(Prop p) => p.Rig.Kind switch { "vape" => Vape, "hose" => Hookah, "bong" => Glass, _ => p.Rig.Thick > .007f ? Cigar : p.Like == "rp_joint" ? Joint : Cigarette };

    private readonly float tempo, together;
    private int taken, run, ash;
    private bool rested;
    internal RpHabit(Random by) => (tempo, together, ash) = (.80f + .45f * by.NextSingle(), .6f + .9f * by.NextSingle(), 2 + by.Next(3));

    /// <summary>Wait: how long from the end of the last one. Again: the same one once more, whatever's in the other hand. Ash: knocked off meanwhile.</summary>
    internal readonly record struct Next(float Wait, DragSaid.Sort Sort, bool Again, bool Ash);

    /// <summary>What comes after the one that's just been had. <paramref name="often"/>: 1 as it is, 2 twice as often. <paramref name="many"/>: so many there are to
    /// puff on by themselves.</summary>
    internal Next After(Prop p, float often, int many, Random by) {
        var pace = Of(p);
        // (how much of it is gone. One that never gets any shorter: about as many as a cigarette has)
        var gone = PropScene.BurnsDown(p) ? 1 - p.Fill : p.Rig.Kind == "smoke" ? MathF.Min(1, taken / 15f) : 0;
        taken++;
        float R() => by.NextSingle();
        if(run > 0) {
            // (one right after the other: the hand's hardly down)
            run--;
            return new(.08f + .75f * R() * R(), R() < .58f ? DragSaid.Sort.Quick : DragSaid.Sort.Usual, true, false);
        }
        var slower = tempo * (1 + .45f * gone) / (Math.Clamp(often, .2f, 4) * (1 + .35f * (Math.Max(many, 1) - 1)));
        // (just lit: the first few are bigger and come sooner)
        if(taken <= 2 && p.Rig.Kind == "smoke") return new((1.1f + 2.2f * R()) * slower, R() < .4f ? DragSaid.Sort.Long : DragSaid.Sort.Usual, false, false);
        var roll = R();
        var knocks = pace.Ash > 0 && --ash <= 0;
        if(knocks) ash = Math.Max(2, pace.Ash - 1 + by.Next(3));
        if(roll < pace.Rests && !rested) {
            rested = true;
            return new((pace.Rest + pace.RestMore * MathF.Pow(R(), 1.3f)) * slower, R() < .55f ? DragSaid.Sort.Long : DragSaid.Sort.Usual, false, knocks);
        }
        rested = false;
        if(roll > 1 - pace.Runs * together) run = 1 + (int)(R() * R() * (pace.Most - .01f));
        var sort = R() is var s && s < .22f + .24f * gone ? DragSaid.Sort.Quick : s > .84f + .12f * gone ? DragSaid.Sort.Long : DragSaid.Sort.Usual;
        return new((pace.Easy + pace.EasyMore * MathF.Pow(R(), 1.5f)) * slower, sort, false, knocks);
    }
}
