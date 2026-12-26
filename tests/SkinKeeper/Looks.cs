using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy.Tests;

// Who's looked at when, for what they wear (source/WornLooks.cs).
internal static class Looks {
    internal static void Run(Action<string, bool, object?> check) {
        var (seen, now, clothes, number) = (new List<nint>(), 0L, "clothes", 0u);
        WornLooks Make() { seen.Clear(); now = 0; return new(who => { seen.Add(who); return $"{clothes} {who}"; }, () => now, _ => number, new()); }
        string Seen() { var said = string.Join(" ", seen); seen.Clear(); return said; }

        var looks = Make();
        looks.Frame();
        var first = looks.Of(1);
        looks.Of(1);
        now = 499;
        looks.Frame();
        check("asked for again within half a second: looked at once", first == "clothes 1" && ReferenceEquals(looks.Of(1), first) && seen.Count == 1, seen.Count);
        now = 500;
        looks.Of(1);
        check("...after that again, and what's the same is the same string", seen.Count == 2 && ReferenceEquals(looks.Of(1), first), seen.Count);
        clothes = "others";
        now = 1000;
        check("other clothes: seen half a second later at most", looks.Of(1) == "others 1", looks.Of(1));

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
        now += 600;
        clothes = "yet others";
        looks.Frame();
        for(var who = 1; who <= 3; who++) looks.Of(who);
        check("no look left for one who was seen before: as it was then", Seen() == "1 2" && looks.Of(3) == "others 3", looks.Of(3));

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
        looks.Of(7);
        seen.Clear();
        clothes = "new";
        check("wanted as it is this moment: looked at, whenever that was last", looks.Look(7) == "new 7" && Seen() == "7", null);

        // ---- somebody else at the address
        looks = Make();
        (number, clothes) = (5, "hers");
        looks.Frame();
        looks.Of(1);
        now = 100;
        (number, clothes) = (6, "his");
        check("somebody else at the address: looked at, however short a time ago she was", looks.Of(1) == "his 1", looks.Of(1));
        looks.Frame();
        (number, clothes) = (7, "another's");
        looks.Of(1);
        looks.Frame();
        looks.Of(2);
        looks.Of(3);
        (number, clothes) = (8, "a fourth's");
        check("...no look left: can't be told yet, not what the one before wore", looks.Of(1) == null, looks.Of(1));
        Seen();
        looks.Frame();
        check("...and looked at in the next frame", Seen() == "1" && looks.Of(1) == "a fourth's 1", looks.Of(1));
        (number, clothes) = (0, "nobody's");
        check("who it is can't be said: as it was", looks.Of(1) == "a fourth's 1", looks.Of(1));

        looks = Make();
        (number, clothes) = (0, "hers");
        looks.Frame();
        looks.Of(1);
        number = 5;
        check("said since: the same one", looks.Of(1) == "hers 1" && Seen() == "1", null);
        (number, clothes) = (6, "his");
        check("...and the next is another", looks.Of(1) == "his 1", looks.Of(1));
    }
}
