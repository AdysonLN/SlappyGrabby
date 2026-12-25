using System;

namespace GrabbySlappy.Tests;

// Which speed is an animation's own (AnimPace, source/AnimPace.cs): with another plugin's rate, without one, and as one comes
// and goes. No game needed.
internal static class Program {
    private static int failed;

    private static void Check(string what, float saw, float want) {
        var ok = MathF.Abs(saw - want) < 0.0001f;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {saw}{(ok ? "" : $"   (wanted: {want})")}");
        if(!ok) failed++;
    }

    private static void Check(string what, bool saw, bool want) => Check(what, saw ? 1f : 0f, want ? 1f : 0f);

    private static int Main() {
        foreach(var rate in new[] { 0.05f, 0.25f, 1f, 2f, 8f }) Check($"rate {rate}", AnimPace.Ok(rate), true);
        foreach(var rate in new[] { 0f, -1f, 0.049f, 8.01f, float.NaN, float.PositiveInfinity, float.NegativeInfinity }) Check($"no rate {rate}", AnimPace.Ok(rate), false);

        Check("told, held and named", AnimPace.Of(0.5f, told: true, held: true, named: true) ?? -1, 0.5f);
        Check("told, not held", AnimPace.Of(0.5f, told: true, held: false, named: true) ?? -1, -1);
        Check("held, not told", AnimPace.Of(0.5f, told: false, held: true, named: true) ?? -1, -1);
        Check("held, not named", AnimPace.Of(0.5f, told: true, held: true, named: false) ?? -1, -1);

        // (no rate: as it's always been)
        Check("found at 1", AnimPace.Own(null, 1f), 1f);
        Check("found at 0.8", AnimPace.Own(null, 0.8f), 0.8f);
        foreach(var found in new[] { 0f, -1f, float.NaN, float.PositiveInfinity }) Check($"found at {found}", AnimPace.Own(null, found), 1f);
        Check("from its own", AnimPace.From(null, 0.8f), 0.8f);
        // (a rate: never kept, whatever it was found at)
        foreach(var found in new[] { 0.5f, 1f, 0f, float.NaN }) Check($"paced, found at {found}", AnimPace.Own(0.5f, found), 1f);
        Check("from the rate", AnimPace.From(0.5f, 1f), 0.5f);

        // (0.5 of theirs at 200% looks like 1: still theirs times ours, and the rate as it is now)
        var own = AnimPace.Own(0.5f, 0.5f);
        Check("0.5 at 200%", AnimPace.From(0.5f, own) * 2f, 1f);
        Check("0.8 at 200%", AnimPace.From(0.8f, own) * 2f, 1.6f);
        Check("back at 100%", AnimPace.From(0.8f, own), 0.8f);
        Check("let go of, at 150%", AnimPace.From(null, own) * 1.5f, 1.5f);
        Check("let go of, back at 100%", AnimPace.From(null, own), 1f);

        // (put back: the rate on what goes on playing, its own on what's easing out)
        Check("put back, playing", AnimPace.Back(0.5f, own, leaving: false), 0.5f);
        Check("put back, playing, no rate", AnimPace.Back(null, 0.8f, leaving: false), 0.8f);
        Check("put back, leaving, no rate", AnimPace.Back(null, 0.8f, leaving: true), 0.8f);
        // (an emote at 200%, then held at 0.5 till the other plugin's animation takes over from it)
        var emote = AnimPace.Own(null, 1f);
        Check("emote at 200%", AnimPace.From(null, emote) * 2f, 2f);
        emote = AnimPace.Own(0.5f, 2f);
        Check("emote held at 0.5, 200%", AnimPace.From(0.5f, emote) * 2f, 1f);
        Check("emote easing out", AnimPace.Back(0.5f, emote, leaving: true), 1f);

        // (held, but on an emote of their own - not named: as found, and put back as found)
        var theirs = AnimPace.Of(0.5f, told: true, held: true, named: false);
        var kept = AnimPace.Own(theirs, 0.8f);
        Check("not named, at 200%", AnimPace.From(theirs, kept) * 2f, 1.6f);
        Check("not named, put back", AnimPace.Back(theirs, kept, leaving: false), 0.8f);

        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
