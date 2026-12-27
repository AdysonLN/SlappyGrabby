using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy.Tests;

// Whose skin is kept and for how long (source/SkinKeeper.cs), in a made-up world: who's where, what they wear, and readings that end when they're
// told to.
internal static class Program {
    private sealed class Skin : KeptSkin {
        internal int Attached;
        internal bool Old;
        internal override bool Outdated => Old;
    }

    private sealed class World {
        internal long Now = 1_000_000;
        internal readonly Dictionary<nint, (string Ident, string Worn)> People = new();
        internal readonly Dictionary<nint, uint> Numbers = new();   // (none: it can't be told whether it's another)
        internal readonly HashSet<nint> Far = new(), First = new();
        internal readonly HashSet<(nint, bool)> Resting = new();    // (reading them, or their ghost's hand, just failed)
        internal readonly List<(nint Who, Skin Skin)> Reads = new();
        internal readonly List<(nint Who, SkinWorld<Skin>.Ghost Request)> Ghosts = new();
        internal readonly List<nint> Dropped = new(), Changed = new();
        internal readonly SkinKeeper<Skin> Keeper;

        internal World() => Keeper = new(new() {
            Now = () => Now, Ident = who => People[who].Ident, Number = who => Numbers.GetValueOrDefault(who), Worn = who => People[who].Worn, Near = who => People.ContainsKey(who) && !Far.Contains(who),
            There = People.ContainsKey, First = First.Contains, Rests = (who, ghost) => Resting.Contains((who, ghost)),
            Read = Resolved, Changed = (who, _, _) => Changed.Add(who), Dropped = Dropped.Add,
            Upgrade = (who, request) => Ghosts.Add((who, request)),
        });

        internal bool SameFiles = true;
        private void Resolved(nint who, Skin skin) {
            skin.Signature = People[who].Worn;
            if(Keeper.Back(who, skin, _ => SameFiles) is { } back) Keeper.Finish(who, skin, true, back);
            else Reads.Add((who, skin));
        }

        internal void Come(nint who, string ident, string worn = "clothes") => People[who] = (ident, worn);
        /// <summary>Whoever was there has gone, nobody said so, and this one's at the address.</summary>
        internal void Replace(nint who, uint number, string ident, string worn = "clothes") { Numbers[who] = number; Come(who, ident, worn); }
        internal void Go(nint who) { People.Remove(who); Keeper.Gone(who); }
        internal Skin Read(nint who, bool ghostHand = false) {
            Keeper.Ask(who, ghostHand);
            End();
            return Keeper.Of(who)!;
        }
        internal void End(int index) => Keeper.Finish(Reads[index].Who, Reads[index].Skin, true);
        internal bool EndGhost(int index, bool current = true) =>
            Keeper.FinishGhost(Ghosts[index].Who, Ghosts[index].Request, current ? static skin => skin.Attached++ : null);
        internal void End() { foreach(var (who, skin) in Reads) Keeper.Finish(who, skin, true); }
        internal string Whose => string.Join(" ", Reads.Select(r => r.Who));
    }

    private static int failed;
    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static int Main() {
        HowLong();
        Replaced();
        Finished();
        GhostHand();
        Turns();
        Failed();
        Redrawn();
        TooMany();
        Looks.Run(Check);
        Console.WriteLine(failed == 0 ? "all fine" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void HowLong() {
        var w = new World();
        w.Come(1, "anna");
        w.Keeper.Ask(1);
        Check("asked for: being read, not given out yet", w.Whose == "1" && w.Keeper.BeingRead(1) && w.Keeper.Of(1) == null, w.Whose);
        w.Keeper.Ask(1);
        Check("asked for again meanwhile: read once", w.Whose == "1", w.Whose);
        var first = w.Read(1);
        Check("read: given out", first != null && first.Ident == "anna" && first.Signature == "clothes" && !w.Keeper.BeingRead(1));

        w.Go(1);
        Check("gone: not given out from that moment, what's made from it is told", w.Keeper.Of(1) == null && w.Dropped.SequenceEqual([1]), string.Join(" ", w.Dropped));
        w.Now += 9_000;
        w.Come(2, "anna");
        w.Keeper.Ask(2);
        Check("back 9 s later at another address, in the same clothes: hers at once, not read again", ReferenceEquals(w.Keeper.Of(2), first) && w.Reads.Count == 1, w.Whose);
        w.Come(1, "berta");
        w.Keeper.Ask(1);
        Check("somebody else where she was, in the same clothes: read", w.Reads.Count == 2 && w.Keeper.Of(1) == null, w.Whose);

        w.Go(2);
        w.Come(3, "anna", "others");
        Check("back in other clothes: read", w.Read(3) is { } other && !ReferenceEquals(other, first) && w.Reads.Count == 3, w.Whose);
        w.Now += 600;
        w.Come(3, "anna");
        w.Keeper.Ask(3);
        Check("then in the first ones again: the first skin, not read", ReferenceEquals(w.Keeper.Of(3), first) && w.Reads.Count == 3 && w.Changed.SequenceEqual([3]), w.Whose);

        w.Go(3);
        w.Now += SkinKeeper<Skin>.GoneMs;
        w.Come(3, "anna");
        w.Keeper.Ask(3);
        Check("back after more than 10 s: read", w.Reads.Count == 4 && w.Keeper.Of(3) == null, w.Whose);

        w.Go(3);
        w.End(w.Reads.Count - 1);
        w.Come(4, "anna");
        w.Keeper.Ask(4);
        Check("gone while it was being read: what came of it is nobody's, read again", w.Reads.Count == 5 && w.Keeper.Of(3) == null && w.Keeper.Of(4) == null, w.Whose);

        w = new World();
        w.Come(1, "");
        w.Read(1);
        w.Go(1);
        w.Come(2, "");
        w.Keeper.Ask(2);
        Check("nobody can say who it was: not kept", w.Reads.Count == 2 && w.Keeper.Of(2) == null, w.Whose);

        w = new World();
        w.Come(1, "anna");
        w.Read(1).Signature = "";
        w.Go(1);
        w.Come(1, "anna");
        w.Keeper.Ask(1);
        Check("one that couldn't be read whole isn't kept either", w.Reads.Count == 2, w.Whose);

        w = new World();
        for(nint who = 1; who <= 40; who++) { w.Come(who, $"p{who}"); w.Read(who); }
        for(nint who = 1; who <= 40; who++) w.Go(who);
        for(nint who = 1; who <= 40; who++) { w.Come(who, $"p{who}"); w.Keeper.Ask(who); w.End(); }
        Check("a crowd gone at once: only the last 16 are kept", w.Reads.Count == 40 + 24 && w.Reads.Skip(40).Select(r => r.Who).SequenceEqual(Enumerable.Range(1, 24).Select(i => (nint)i)), w.Reads.Count);

        w = new World();
        foreach(nint who in new nint[] { 1, 2, 3 }) { w.Come(who, $"p{who}"); w.Read(who); }
        w.Far.Add(1);
        w.Now += 100_000;
        w.Keeper.Ask(3);
        w.Now += 30_000;
        w.Keeper.Tidy();
        Check("not asked for in two minutes and far off: let go of; near, or asked for since: not",
            w.Dropped.SequenceEqual([1]) && w.Keeper.Of(1) == null && w.Keeper.Of(2) != null && w.Keeper.Of(3) != null, string.Join(" ", w.Dropped));
        w.Keeper.Forget(who => who == 2);
        w.Keeper.Ask(2);
        Check("told to forget one: only that one, and read again", w.Dropped.SequenceEqual([1, 2]) && w.Keeper.Of(2) == null && w.Keeper.Of(3) != null, string.Join(" ", w.Dropped));
        w.Go(3);
        w.Keeper.Clear();
        w.Come(3, "p3");
        w.Keeper.Ask(3);
        Check("told to forget all: those just gone too", w.Keeper.Count == 1 && w.Keeper.Of(3) == null, w.Keeper.Count);
    }

    /// <summary>Somebody else at an address, and nobody said that the one before had gone (Presence.Acts is off). What they wear is said as it was
    /// last seen: the same.</summary>
    private static void Replaced() {
        var w = new World();
        w.Replace(1, 5, "anna");
        var annas = w.Read(1);
        w.Replace(1, 6, "berta");
        w.Keeper.Ask(1);
        Check("somebody else at the address: the last one's skin isn't given out, theirs is read", w.Keeper.Of(1) == null && w.Reads.Count == 2 && w.Dropped.SequenceEqual([1]) && w.Changed.Count == 0, w.Whose);
        w.End();
        Check("...then theirs is", ReferenceEquals(w.Keeper.Of(1), w.Reads[1].Skin) && w.Keeper.Of(1)!.Ident == "berta", w.Keeper.Of(1)?.Ident);
        w.Replace(2, 7, "anna");
        w.Keeper.Ask(2);
        Check("...and hers was kept: at another address by now, not read again", ReferenceEquals(w.Keeper.Of(2), annas) && w.Reads.Count == 2, w.Whose);
        w.Replace(2, 8, "carla");
        w.Keeper.Ask(2);
        Check("...nor is it given to the next one there", w.Keeper.Of(2) == null && w.Reads.Count == 3, w.Whose);

        w = new World();
        w.Replace(1, 5, "anna");
        var first = w.Read(1);
        w.Replace(1, 6, "anna");
        w.Keeper.Ask(1);
        Check("the same person with another number (another zone): not read again", ReferenceEquals(w.Keeper.Of(1), first) && w.Reads.Count == 1 && w.Dropped.Count == 0, w.Whose);
        w.Replace(1, 6, "berta");
        w.Keeper.Ask(1);
        Check("...the number noted: who they are isn't asked each time", ReferenceEquals(w.Keeper.Of(1), first), w.Whose);
        w.Replace(1, 7, "berta");
        w.Keeper.Ask(1);
        Check("...another after that is another", w.Keeper.Of(1) == null && w.Reads.Count == 2, w.Whose);

        w = new World();
        w.Replace(1, 5, "");
        w.Read(1);
        w.Replace(1, 6, "");
        w.Keeper.Ask(1);
        Check("two that nobody can tell who they are: another", w.Keeper.Of(1) == null && w.Reads.Count == 2, w.Whose);

        w = new World();
        w.Replace(1, 5, "anna");
        w.Read(1);
        w.Replace(1, 0, "berta");
        w.Keeper.Ask(1);
        Check("no number: as if it were the same", w.Keeper.Of(1) != null && w.Reads.Count == 1, w.Whose);
        w = new World();
        w.Replace(1, 0, "anna");
        w.Read(1);
        w.Replace(1, 5, "anna");
        w.Keeper.Ask(1);
        w.Replace(1, 6, "berta");
        w.Keeper.Ask(1);
        Check("...had later: known by it from then on", w.Keeper.Of(1) == null && w.Reads.Count == 2, w.Whose);

        w = new World();
        w.Replace(1, 5, "anna");
        w.Keeper.Ask(1, true);
        w.Replace(1, 6, "berta");
        w.Keeper.Ask(1);
        w.End(0);
        Check("another while the first one's was being read: what comes of that isn't given out, and theirs is without her ghost's hand",
            w.Keeper.Of(1) == null && w.Reads.Count == 2 && !w.Reads[1].Skin.IncludeGhostHand, w.Whose);

        w = new World();
        w.Replace(1, 5, "anna");
        w.Read(1);
        w.Keeper.Ask(1, true);
        w.Replace(1, 6, "anna");
        w.Keeper.Ask(1, true);
        var stale = w.EndGhost(0);
        w.Keeper.Ask(1, true);
        w.Keeper.Ask(1, true);
        Check("a hand from before the redraw can't attach to the same skin", !stale && w.Keeper.Of(1) == w.Reads[0].Skin &&
            w.Reads.Count == 1 && w.Ghosts.Count == 2 && w.Ghosts[1].Request.Number == 6, w.Whose);
        w = new World();
        w.Replace(1, 5, "anna");
        w.Read(1);
        w.Keeper.Ask(1, true);
        w.Replace(1, 6, "berta");
        stale = w.EndGhost(0);
        w.Keeper.Ask(1);
        Check("...somebody else: not put in place", !stale && w.Keeper.Of(1) == null && w.Reads.Count == 2, w.Whose);
    }

    private static void Finished() {
        var w = new World();
        w.Come(1, "first");
        w.Keeper.Ask(1);
        var old = w.Reads[0].Skin;
        w.Go(1);
        w.Come(1, "next");
        w.Keeper.Ask(1);
        var next = w.Reads[1].Skin;
        w.Keeper.Finish(1, old, true);
        Check("late result at a reused address: the next reading is untouched", !old.Done && w.Keeper.Pending(1, next));
        w.Keeper.Finish(1, next, false);
        Check("redrawn while reading: nothing published", !next.Done && !w.Keeper.BeingRead(1) && w.Keeper.Of(1) == null);
        w.Keeper.Ask(1);
        var current = w.Reads[2].Skin;
        w.Keeper.Finish(1, current, true);
        w.Keeper.Ask(1, true);
        Check("a failed hand upgrade leaves the first skin in place", !w.EndGhost(0, false) && w.Keeper.Of(1) == current && !current.IncludeGhostHand);

        w.Go(1);
        w.Come(2, "next");
        w.SameFiles = false;
        w.Keeper.Ask(2);
        var changed = w.Reads[^1].Skin;
        Check("back with other files under the same names: a fresh reading", changed != current && w.Keeper.Pending(2, changed));
        w.Replace(2, 7, "replacement");
        w.Keeper.Finish(2, changed, true);
        Check("replaced after resolving, before publication: nothing given out", !changed.Done && w.Keeper.Of(2) == null);
        w.SameFiles = true;
        w.Come(3, "next");
        w.Keeper.Ask(3);
        Check("the first files return on another draw: the retained skin", w.Keeper.Of(3) == current);
        w.Go(3);
        w.Come(4, "next");
        w.Keeper.Ask(4, true);
        Check("a retained skin gets just the hand it was missing", w.Keeper.Of(4) == current && w.Ghosts[^1].Request.Skin == current && w.Ghosts[^1].Who == 4);
    }

    private static void GhostHand() {
        var w = new World();
        w.Come(1, "anna");
        var plain = w.Read(1);
        w.Now += 10;
        w.Keeper.Ask(1, true);
        Check("the ghost uses the skin in place", w.Reads.Count == 1 && w.Ghosts.Single().Request.Skin == plain && w.Keeper.Of(1) == plain, w.Whose);
        w.Keeper.Ask(1, true);
        Check("...once", w.Ghosts.Count == 1 && !plain.IncludeGhostHand, w.Whose);
        Check("...and attaches to that skin", w.EndGhost(0) && plain.IncludeGhostHand && w.Keeper.Of(1) == plain && w.Dropped.Count == 0);
        w.Now += 600;
        w.Come(1, "anna", "others");
        w.Keeper.Ask(1);
        Check("other clothes: read with the hand from then on", w.Reads.Count == 2 && w.Reads[1].Skin.IncludeGhostHand && w.Keeper.BeingRead(1), w.Whose);
        w = new World();
        w.Come(1, "anna");
        w.Read(1);
        w.Keeper.Ask(1, true);
        w.Now += 600;
        w.Come(1, "anna", "others");
        w.Keeper.Ask(1);
        var stale = w.EndGhost(0);
        w.Keeper.Ask(1);
        Check("other clothes while the hand's being read: what comes of that isn't put in", !stale && w.Keeper.Of(1) == null && w.Reads.Count == 2 && w.Reads[1].Skin.Signature == "others", w.Whose);

        w = new World();
        w.Come(1, "same");
        w.Keeper.Ask(1);
        w.Keeper.Ask(1, true);
        w.End(0);
        w.Keeper.Tidy();
        plain = w.Keeper.Of(1)!;
        w.Go(1);
        w.Come(1, "same");
        w.Keeper.Ask(1, true);
        Check("a late ghost can't answer the next request even on the same skin and number",
            w.Reads.Count == 1 && w.Ghosts.Count == 2 && !w.EndGhost(0) && !plain.IncludeGhostHand &&
            w.EndGhost(1) && plain.IncludeGhostHand && plain.Attached == 1 && w.Keeper.Of(1) == plain);
    }

    /// <summary>A reading that threw does so again: told to rest, nothing's begun.</summary>
    private static void Failed() {
        var w = new World();
        w.Come(1, "anna");
        w.Keeper.Ask(1);
        w.Resting.Add((1, false));
        w.Keeper.Finish(1, w.Reads[0].Skin, false);
        for(var i = 0; i < 100; i++) { w.Keeper.Ask(1); w.Keeper.Tidy(); }
        Check("its reading failed: asked for a hundred times, not begun again", w.Reads.Count == 1 && !w.Keeper.BeingRead(1), w.Whose);
        w.Resting.Clear();
        w.Read(1);
        Check("...till it has rested", w.Reads.Count == 2 && w.Keeper.Of(1) != null, w.Whose);

        w.Keeper.Ask(1, true);
        w.Resting.Add((1, true));
        w.EndGhost(0, false);
        for(var i = 0; i < 100; i++) w.Keeper.Ask(1, true);
        Check("the ghost's hand failed: not begun again either, the skin stays", w.Ghosts.Count == 1 && w.Keeper.Of(1) != null, w.Ghosts.Count);
        w.Resting.Clear();
        w.Keeper.Ask(1, true);
        Check("...till that has rested", w.Ghosts.Count == 2 && w.EndGhost(1), w.Ghosts.Count);

        w = new World();
        for(nint who = 1; who <= 3; who++) { w.Come(who, $"p{who}"); w.Keeper.Ask(who); }
        w.Resting.Add((3, false));   // (measured meanwhile, and that failed)
        w.End();
        w.Keeper.Tidy();
        Check("failed while it waited for its turn: gives it up", w.Whose == "1 2" && !w.Keeper.BeingRead(3), w.Whose);
    }

    /// <summary>Drawn anew in the same clothes, and what's worn was found out by a measurement before the skin was wanted again.</summary>
    private static void Redrawn() {
        var w = new World { SameFiles = false };
        w.Come(1, "anna");
        w.Read(1).Old = true;
        var next = w.Read(1);
        Check("a skin of a draw that's gone, the same worn: read again", w.Reads.Count == 2 && !next.Old, w.Reads.Count);
        w.Keeper.Ask(1);
        Check("...once", w.Reads.Count == 2, w.Reads.Count);
    }

    /// <summary>A crowd close by in heavy clothes: together they don't take more than so much.</summary>
    private static void TooMany() {
        var w = new World();
        const int Fit = 8;
        for(nint who = 1; who <= Fit; who++) { w.Come(who, $"p{who}"); w.Read(who).Bytes = SkinKeeper<Skin>.MostBytes / Fit; w.Now += 1000; }
        w.Now += 600_000;
        w.Keeper.Tidy();
        Check("as many as fit, near and long not asked for: all stay", w.Dropped.Count == 0, string.Join(" ", w.Dropped));
        w.First.Add(1);
        w.Keeper.Ask(2);
        w.Come(9, "p9");
        w.Read(9).Bytes = SkinKeeper<Skin>.MostBytes / Fit + 1;
        w.Now += SkinKeeper<Skin>.IdleMs - 1;
        w.Keeper.Tidy();
        Check("one more: those not asked for longest go, none of those your hands are on, asked for since, or that would fit",
            w.Dropped.SequenceEqual([3, 4]) && w.Keeper.Count == 7, string.Join(" ", w.Dropped));
        for(nint who = 1; who <= 9; who++) if(w.Keeper.Of(who) is { } big) { big.Bytes = SkinKeeper<Skin>.MostBytes; w.Keeper.Ask(who); }
        w.Now += 6000;
        w.Keeper.Tidy();
        Check("all of them asked for just now: they stay, however much it is", w.Keeper.Count == 7, w.Keeper.Count);
        w.Keeper.Ask(3);
        Check("one let go of is wanted: read again", w.Reads[^1].Who == 3 && w.Keeper.BeingRead(3), w.Whose);
    }

    private static void Turns() {
        static World Crowd(int count) { var w = new World(); for(nint who = 1; who <= count; who++) w.Come(who, $"p{who}", $"clothes {who}"); return w; }
        var w = Crowd(3);
        foreach(nint who in new nint[] { 1, 2, 3 }) w.Keeper.Ask(who);
        Check("three asked for: two are read, the third waits", w.Whose == "1 2" && w.Keeper.BeingRead(3), w.Whose);
        w.Keeper.Tidy();
        Check("...as long as those two take", w.Whose == "1 2", w.Whose);
        w.End(0);
        w.Keeper.Tidy();
        Check("...and has its turn when one is through", w.Whose == "1 2 3" && w.Reads[2].Skin.Signature == "clothes 3", w.Whose);

        w = Crowd(6);
        w.First.Add(3);
        foreach(nint who in new nint[] { 1, 2, 3, 4, 5, 6, 4 }) w.Keeper.Ask(who);
        for(var i = 0; i < 4; i++) { w.End(); w.Keeper.Tidy(); }
        Check("the one held first, then the one asked for last", w.Whose == "1 2 3 4 6 5", w.Whose);

        w = Crowd(4);
        foreach(nint who in new nint[] { 1, 2, 3, 4 }) w.Keeper.Ask(who);
        w.Now += 6_000;
        w.Keeper.Ask(3);
        w.Now += 6_000;
        w.End();
        w.Keeper.Tidy();
        Check("nobody asked for it again in 10 s: forgotten, the others not", w.Whose == "1 2 3" && !w.Keeper.BeingRead(4) && w.Keeper.Count == 3, w.Whose);

        w = Crowd(3);
        w.Read(3);
        foreach(nint who in new nint[] { 1, 2 }) w.Keeper.Ask(who);
        w.Come(3, "p3", "others");
        w.Keeper.Ask(3);
        w.Now += 12_000;
        w.Keeper.Tidy();
        Check("other clothes, and forgotten while they waited: what was made from the first ones is told", w.Whose == "3 1 2" && w.Keeper.Of(3) == null && w.Dropped.SequenceEqual([3]), string.Join(" ", w.Dropped));

        w = Crowd(4);
        foreach(nint who in new nint[] { 1, 2, 3, 4 }) w.Keeper.Ask(who);
        w.People.Remove(3);   // (nobody has said so yet)
        w.Go(4);
        w.End();
        w.Keeper.Tidy();
        Check("gone while they waited: no turn, nothing's read at their address", w.Whose == "1 2" && w.Keeper.Count == 2, w.Whose);

        w = Crowd(3);
        foreach(nint who in new nint[] { 1, 2, 3 }) w.Keeper.Ask(who);
        w.Come(3, "p3", "others");
        w.Keeper.Ask(3, true);
        w.End();
        w.Keeper.Tidy();
        Check("changed while they waited, and the ghost's hand wanted by then: read once, as they are now, with it",
            w.Whose == "1 2 3" && w.Reads[2].Skin is { Signature: "others", IncludeGhostHand: true }, w.Whose);

        w = Crowd(3);
        w.Read(3);
        foreach(nint who in new nint[] { 1, 2 }) w.Keeper.Ask(who);
        w.Keeper.Ask(3, true);
        Check("the hand waits for a turn too, what's there is given out meanwhile", w.Whose == "3 1 2" && w.Keeper.Of(3) != null, w.Whose);
        w.Now += 12_000;
        w.Keeper.Tidy();
        w.Keeper.Ask(1);
        w.End();
        w.Keeper.Ask(3, true);
        Check("...forgotten as the others are, and asked for again", w.Whose == "3 1 2" && w.Ghosts.Count == 1 && w.Ghosts[0].Request.Skin == w.Keeper.Of(3), w.Whose);

        w = Crowd(4);
        foreach(nint who in new nint[] { 1, 2 }) w.Keeper.Ask(who);
        w.Go(1);
        w.Keeper.Ask(3);
        Check("gone while it's read: it still counts as one of the two till it's over", w.Whose == "1 2", w.Whose);
    }
}
