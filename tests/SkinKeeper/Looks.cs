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
        looks.Ask(1, WornLooks.Need.Skin | WornLooks.Need.Ghost);
        looks.Ask(1, WornLooks.Need.Surface);
        var asks = new List<WornLooks.Need>();
        looks.Take((_, need) => asks.Add(need));
        looks.Ask(1, WornLooks.Need.Ghost);
        number++;
        looks.Take((_, need) => asks.Add(need));
        check("one request for all three, none carried over to a replacement", asks is [var all] &&
            all == (WornLooks.Need.Skin | WornLooks.Need.Ghost | WornLooks.Need.Surface) && !looks.Current(1, back), asks.Count);

        var path = Path.GetTempFileName();
        try {
            var files = new WornLooks.Files();
            files.Add(path);
            var draw = looks.Look(1, 456);
            var accepted = draw.Accept(files);
            var firstModel = new WornModel(path, (1, 2));
            File.AppendAllText(path, "added");
            File.SetLastWriteTimeUtc(path, new DateTime(firstModel.Revision.Written, DateTimeKind.Utc));
            var changed = new WornLooks.Files();
            changed.Add(path);
            check("same name and date, new length: another revision and shelf entry", !files.Still() && changed.Still() &&
                files.Revision != changed.Revision && firstModel != new WornModel(path, (1, 2)), null);
            check("an upgrade read from a replacement file needs a fresh draw check", accepted && !draw.Accept(changed) &&
                !looks.Current(1, draw) && draw != looks.Look(1, 456), null);
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(-1));
            check("same length, new date: read again", !changed.Still(), null);
        } finally { File.Delete(path); }
    }
}
