using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GrabbySlappy.Tests;

// Who's looked at when, for what they wear (source/WornLooks.cs).
internal static class Looks {
    internal static void Run(Action<string, bool, object?> check) {
        var (seen, now, clothes, number) = (new List<nint>(), 0L, 1UL, 0u);
        WornLooks Make() { seen.Clear(); now = 0; return new(who => { seen.Add(who); return clothes; }, () => now, _ => number); }
        string Seen() { var said = string.Join(" ", seen); seen.Clear(); return said; }

        var looks = Make();
        looks.Frame();
        var first = looks.Of(1);
        looks.Of(1);
        now = 499;
        looks.Frame();
        check("asked for again within half a second: looked at once", first is { Length: > 0 } && ReferenceEquals(looks.Of(1), first) && seen.Count == 1, seen.Count);
        now = 500;
        looks.Of(1);
        check("...after that again, and what's the same is the same string", seen.Count == 2 && ReferenceEquals(looks.Of(1), first), seen.Count);
        clothes++;
        now = 1000;
        check("other clothes: seen half a second later at most", looks.Of(1) is { } other && other != first, looks.Of(1));

        looks = Make();
        looks.Frame();
        var said = Enumerable.Range(1, 5).Select(who => looks.Of(who)).ToArray();
        check("five asked for in one frame: two are looked at, the others can't be told yet", Seen() == "1 2" && said[1] != null && said.Skip(2).All(s => s == null), said.Count(s => s != null));
        looks.Frame();
        for(var who = 1; who <= 5; who++) looks.Of(who);
        var second = Seen();
        looks.Frame();
        for(var who = 1; who <= 5; who++) looks.Of(who);
        check("...the others in the next frames, two in each", second == "3 4" && Seen() == "5", second);
        var third = looks.Of(3);
        now += 600;
        clothes++;
        looks.Frame();
        for(var who = 1; who <= 3; who++) looks.Of(who);
        check("no look left for one who was seen before: as it was then", Seen() == "1 2" && third != null && looks.Of(3) == third, looks.Of(3));

        looks = Make();
        var turns = new HashSet<nint>();
        for(var frame = 0; frame < 300; frame++) {
            now += 16;
            looks.Frame();
            for(nint who = 1; who <= 150; who++) looks.Of(who);
            turns.UnionWith(seen);
            if(seen.Count > WornLooks.AFrame) { check("two in a frame", false, seen.Count); break; }
            seen.Clear();
        }
        check("a hundred and fifty asked for in every frame: each has its turn, never more than two in one", turns.Count == 150, turns.Count);
        looks.Frame();
        var before = looks.Of(7);
        seen.Clear();
        var copied = looks.Look(7, ++clothes);
        check("a fresh copy counts as a look without another scan", copied.Worn != before && looks.Of(7) == copied.Worn && Seen() == "", null);

        // ---- a model's file that couldn't be opened
        looks = Make();
        looks.Frame();
        var incomplete = looks.Look(1, 5);
        var tries = new List<long>();
        for(now = 0; now < 60_000; now += 100) {
            looks.Frame();
            incomplete.Incomplete(now);   // (each reading finds it the same)
            if(looks.Look(1, 5) is var again && again != incomplete) { tries.Add(now); check("...the one before isn't in use", incomplete.Changed && again.Worn != incomplete.Worn, null); incomplete = again; }
        }
        check("read without a model: again four seconds after each reading, three times", string.Join(" ", tries) == "4000 8100 12200", string.Join(" ", tries));
        incomplete = looks.Look(1, 6);
        incomplete.Incomplete(now);
        now += WornLooks.Generation.RetryMs;
        check("...drawn anew it has its three tries again", looks.Look(1, 6) != incomplete, null);
        looks.Look(1, 6);
        now += 60_000;
        check("read whole: not again", looks.Look(1, 6) == looks.Look(1, 6), null);

        // ---- somebody else at the address
        looks = Make();
        number = 5;
        looks.Frame();
        first = looks.Of(1);
        now = 100;
        number++;
        check("somebody else at the address in the same clothes: looked at again", looks.Of(1) is { } next && next != first && seen.Count == 2, looks.Of(1));
        looks.Frame();
        number++;
        var previous = looks.Of(1);
        looks.Frame();
        looks.Of(2);
        looks.Of(3);
        number++;
        check("...no look left: can't be told yet, not what the one before wore", looks.Of(1) == null, looks.Of(1));
        Seen();
        looks.Frame();
        var fourth = looks.Of(1);
        check("...and looked at in the next frame", Seen() == "1" && fourth != null && fourth != previous, fourth);
        number = 0;
        check("who it is can't be said: as it was", looks.Of(1) == fourth, looks.Of(1));

        looks = Make();
        looks.Frame();
        first = looks.Of(1);
        number = 5;
        check("said since: the same one", looks.Of(1) == first && Seen() == "1", null);
        number++;
        check("...and the next is another", looks.Of(1) is { } last && last != first, looks.Of(1));

        var old = looks.Look(1, 123);
        looks.Look(1, 456);
        var back = looks.Look(1, 123);
        check("changed back while reading: only the last copy fits", !looks.Current(1, old) && looks.Current(1, back), null);
        check("a changed draw settles before its files are asked for", !back.Settled(now + 99) && back.Settled(now + 100), null);
        var loading = looks.Look(2, 123);
        check("a redraw while the worker runs can't come back as the old draw", !loading.Matches(0) &&
            !loading.Matches(123) && !looks.Current(2, loading) && looks.Look(2, 123) != loading, null);
        looks.Ask(1, WornLooks.Need.Skin | WornLooks.Need.Ghost);
        looks.Ask(1, WornLooks.Need.Surface);
        var asks = new List<WornLooks.Need>();
        looks.Take((_, need) => asks.Add(need));
        looks.Ask(1, WornLooks.Need.Ghost);
        number++;
        looks.Take((_, need) => asks.Add(need));
        check("one request for all three, none carried over to a replacement", asks is [var all] &&
            all == (WornLooks.Need.Skin | WornLooks.Need.Ghost | WornLooks.Need.Surface) && !looks.Current(1, back), asks.Count);

        var reader = new Ape.BodyReader(_ => null);
        var input = new Ape.OutfitInput(201, [new(0, new(["root"], [-1], [new(default, System.Numerics.Quaternion.Identity, System.Numerics.Vector3.One)]))], []);
        var outfit = reader.Open(input);
        Ape.OutfitVersion Version(ulong draw, WornLooks.Files files) => Ape.OutfitAnswer.Ready(new(draw, files.Revision), outfit).Version;

        var crowd = Make();
        var on = crowd.Look(8, clothes);
        var same = new WornLooks.Files();
        var light = reader.PrepareMeasures(on.Version, input);
        var copy = new WornLooks.Prepared(input, new ModPaths(), light);
        check("measures alone can start without binding the outfit", on.Accept(same, light.Version, copy) &&
            on.Answer(null, false).Equals(light), on.Version);
        check("late hits wait for a binding of the same copy", on.Answer(null, true).State == Ape.OutfitState.Pending &&
            on.Copy == copy, null);
        var bound = on.Copy is { } saved ? Ape.OutfitAnswer.Ready(on.Version, reader.Open(saved.Input)) : default;
        check("one bound outfit for hits and measures, no second copy", on.Accept(same, bound.Version) && on.Copy == null &&
            on.Answer(outfit, true).Equals(bound) && on.Answer(outfit, false).Equals(bound), on.Version);
        var otherDraw = crowd.Look(9, clothes);
        otherDraw.Accept(same, light.Version, copy);
        crowd.DropMeasures();
        check("measurements off: copies go, the skin and its version stay", otherDraw.Copy == null &&
            otherDraw.Answer(null, false).State == Ape.OutfitState.Pending && otherDraw.Version == light.Version &&
            on.Answer(outfit, true).Equals(bound), null);
        otherDraw.Failed("missing", 1000);
        check("the crowd hears the failure once and can ask again", otherDraw.Answer(null, false).Failure == "missing" &&
            otherDraw.Answer(null, false).State == Ape.OutfitState.Pending, null);
        check("...the draw rests for fifteen seconds after it, its ghost's hand doesn't", otherDraw.Rests(1000) && otherDraw.Rests(15_999) &&
            !otherDraw.Rests(16_000) && !otherDraw.Rests(1000, ghost: true) && !on.Rests(1000), null);
        otherDraw.GhostFailed(20_000);
        check("...nor does a failed hand keep its skin waiting", otherDraw.Rests(20_001, ghost: true) && !otherDraw.Rests(20_001), null);
        crowd.Forget(9);
        var replacement = crowd.Look(9, clothes);
        check("a replacement can't take the worker's answer even in identical clothes", crowd.ForCrowd(9, otherDraw) == default &&
            crowd.ForCrowd(9, null) == replacement.Version, replacement.Version);
        clothes++;
        check("changed on the worker's last frame, even inside half a second", crowd.ForCrowd(8, on) == default &&
            on.Answer(outfit, true).State == Ape.OutfitState.Pending, on.Changed);

        var path = Path.GetTempFileName();
        try {
            var files = new WornLooks.Files();
            files.Add(path);
            var draw = looks.Look(1, 456);
            var version = Version(456, files);
            check("a completed outfit belongs to its own draw", !draw.Accept(files, Version(123, files)) &&
                draw.Version.Content == 0 && draw.Accept(files, version) && draw.Version == version, draw.Version);
            var again = looks.Look(2, 789);
            check("another draw of the same outfit has the same content", again.Accept(files, Version(789, files)) &&
                again.Worn == draw.Worn && again.Version.Draw != draw.Version.Draw, again.Version);
            looks.Forget(2);
            check("gone and back at the same address: the old surface can't finish for this draw",
                looks.Look(2, 789) != again && !looks.Current(2, again) && again.Changed, null);
            var written = File.GetLastWriteTimeUtc(path);
            File.AppendAllText(path, "added");
            File.SetLastWriteTimeUtc(path, written);
            var changed = new WornLooks.Files();
            changed.Add(path);
            check("same name and date, new length: another revision", !files.Still() && changed.Still() &&
                files.Revision != changed.Revision, null);
            check("an upgrade read from a replacement file needs a fresh draw check", !draw.Accept(changed, Version(456, changed)) &&
                !looks.Current(1, draw) && draw != looks.Look(1, 456), null);
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(-1));
            check("same length, new date: read again", !changed.Still(), null);
        } finally { File.Delete(path); }
    }
}
