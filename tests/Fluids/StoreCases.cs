global using static GrabbySlappy.FrameTime;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>What's kept, piece by piece: how many there are, the most there may be, and what each way of taking some takes.</summary>
internal static class StoreCases {
    private static readonly string floor = "f0,0", body = KeptGroup.On(7);

    private static KeptBlob Blob(nint whose = 0, double until = double.MaxValue, float x = 0) => new() { Shooter = whose, ExpireAt = until, Centre = new(x, 0, 0), Where = new(x, 0, 0) };
    private static KeptStrand Strand(float x = 0) => new() { P = [new() { State = 2 }, new() { State = 3, At = new(x, 0, 0) }], Count = 2 };
    private static int Full(KeptStore store) => store.Groups.Sum(g => g.Blobs.Count + g.Strands.Count);

    private static void Run() {
        var store = new KeptStore();
        var first = Blob();
        store.Add(floor, 0, default, first);
        var blobs = Enumerable.Range(0, KeptStore.KeptBlobsMost).Select(_ => Blob()).ToArray();
        for(var i = 0; i < blobs.Length - 1; i++) store.Add(i % 2 == 0 ? floor : body, i % 2 == 0 ? 0u : 7u, default, blobs[i]);
        var fits = store.Has(floor, first) && store.Count == KeptStore.KeptBlobsMost;
        store.Add(body, 7, default, blobs[^1]);
        Check("one more blob than the most: the oldest goes, whoever's it is", fits && !store.Has(floor, first) && store.Has(floor, blobs[0]) && store.Has(body, blobs[^1]) && store.Count == KeptStore.KeptBlobsMost, store.Count);
        var strands = Enumerable.Range(0, KeptStore.KeptStrandsMost + 1).Select(_ => Strand()).ToArray();
        foreach(var s in strands) store.Add(body, 7, default, s);
        Check("...a strand the same, and no blob for it", !store.Has(body, strands[0]) && store.Has(body, strands[1]) && store.Has(floor, blobs[0]) && store.Count == KeptStore.KeptBlobsMost + KeptStore.KeptStrandsMost, store.Count);

        store.Clear();
        var (own, sent) = (Blob(), Enumerable.Range(0, 700).Select(_ => Blob()).ToArray());
        store.Add(floor, 0, default, own);
        var set = store.GroupFor(body, 7, default);
        foreach(var b in sent) store.AddSent(set, b);
        store.Add(floor, 0, default, Blob());
        Check("what a pair sent: over the most by itself, nothing makes way for it", store.Has(floor, own) && store.Count == 702 && Full(store) == 702, store.Count);
        store.TakeGroup(body);
        Check("...gone as a whole", store.Count == 2 && store.Find(body) == null, store.Count);

        store.Clear();
        var (kept, late, far, other) = (Blob(5), Blob(5, 100), Blob(5, 200, 30), Blob(6, 200));
        foreach(var b in new[] { kept, late, far, other }) store.Add(floor, 0, default, b);
        store.TakeExpired(default, 25, 99);
        Check("time left, but walked away from: gone - what has no time stays wherever", store.Has(floor, late) && !store.Has(floor, far) && store.Has(floor, kept));
        store.Shorten(5, 10, 0);
        Check("theirs shrinks to a tenth, ten seconds at least - nobody else's, and none that stays", late.ExpireAt == 10 && other.ExpireAt == 200 && kept.ExpireAt == double.MaxValue, late.ExpireAt);
        store.TakeExpired(default, 25, 10);
        Check("its time up: gone", !store.Has(floor, late) && store.Count == 2);

        store.Clear();
        var (near, away, on) = (Strand(0.9f), Strand(1.1f), Strand());
        store.Add(floor, 0, default, near);
        store.Add(floor, 0, default, away);
        store.Add(body, 7, default, on);
        Check("swept: a metre round, on the floor only", store.TakeFloor(default, 1) && !store.Has(floor, near) && store.Has(floor, away) && store.Has(body, on) && !store.TakeFloor(default, 1));

        // (every way there is, in any order: counted as they come and go, and all of them counted)
        store.Clear();
        var dice = new Random(5);
        var all = new List<(string Key, KeptPiece Piece)>();
        string wrong = "";
        for(var turn = 0; turn < 6000 && wrong == ""; turn++) {
            var owner = (uint)dice.Next(4);
            var key = owner == 0 ? $"f{dice.Next(3)},0" : KeptGroup.On(owner);
            var what = dice.Next(100);
            if(what < 80) {
                KeptPiece piece = dice.Next(4) == 0 ? Strand(dice.Next(12)) : Blob(dice.Next(3), dice.Next(3) == 0 ? turn + dice.Next(400) : double.MaxValue, dice.Next(12));
                store.Add(key, owner, default, piece);
                all.Add((key, piece));
            } else if(what < 88 && all.Count > 0) { var (k, p) = all[dice.Next(all.Count)]; store.Take(k, p); }   // (gone already, now and then)
            else if(what < 91 && owner != 0) store.AddSent(store.GroupFor(key, owner, default), Blob());
            else if(what < 95) store.TakeFloor(new(dice.Next(12), 0, 0), 1);
            else if(what < 98) store.TakeExpired(default, 25, turn);
            else if(what == 98) store.TakeGroup(key);
            else if(dice.Next(10) == 0) store.Clear();
            if(store.Count != Full(store)) wrong = $"turn {turn} ({what}): {store.Count}, really {Full(store)}";
        }
        Check("counted as they come and go: as many as there are, 6000 turns long", wrong == "" && all.Count > 4000, wrong);

        var made = 0;
        var newest = new Newest<int, string>(3);
        string Asked(int i) => newest.Get(i, n => { made++; return $"{n}"; });
        foreach(var i in new[] { 1, 2, 3, 1, 4, 1, 3 }) Asked(i);
        var (few, right) = (made, Asked(4) == "4");
        Asked(2);
        Check("the last few: past them only the one not asked for the longest goes", few == 4 && right && made == 5, $"{few}, {made}");
    }
}
