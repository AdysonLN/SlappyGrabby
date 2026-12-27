using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace GrabbySlappy.Tests;

// The tree goes by the drawn character, even with a temporary collection over a saved assignment.
internal static class Paths {
    private const string Hand = "chara/equipment/e0000/model/c0201e0000_glv.mdl", Body = "chara/human/c0201/obj/body/b0001/model/c0201b0001_top.mdl";
    private const string File = @"D:\mods\a.mdl", Swap = "chara/equipment/e0001/model/c0101e0001_top.mdl";

    internal static void Run(Action<string, bool, object?> check) {
        check("Penumbra's released path calls", ModPaths.ResolveGameObjectPath == "Penumbra.ResolveGameObjectPath" &&
            ModPaths.ResourcePaths == "Penumbra.GetGameObjectResourcePaths.V5", null);
        var saved = Guid.NewGuid();
        var temporary = Guid.NewGuid();
        var draw = ModPaths.Source.Of(1, 1, temporary);
        var tree = new Dictionary<string, HashSet<string>> {
            ["|collection|d:/MODS/a.mdl"] = [Body, "a.mtrl", Hand.Replace("0201", "0101"), Hand],
            [Swap] = [Body], [@"D:\mods\race.pbd"] = [ModPaths.Human.ToLowerInvariant()],
        };
        var paths = new ModPaths();
        var asked = false;
        var batches = 0;
        (int, string[], string[][]) Batch(Guid id, string[] games, string[] files) { batches++; return (0, games, []); }
        var step = paths.Ask(ref asked, () => draw, () => tree, default);
        paths.Match([File, Swap], Batch);
        check("one tree, including a game file swapped for another and the collection's race file", step == ModPaths.Step.Ready &&
            batches == 0 && paths.GamePath(Swap, 1, 201) == Body && paths.RaceFile == "D:/mods/race.pbd", paths.RaceFile);
        check("one file in two slots: the slot before the race", paths.GamePath(File, 1, 101) == Body && paths.GamePath(File, 2, 201) == Hand, null);
        check("one tree a tick", new ModPaths().Ask(ref asked, () => draw, () => tree, default) == ModPaths.Step.Later, null);
        check("the saved assignment takes over: the old answer no longer fits", !paths.Still(ModPaths.Source.Of(1, 1, saved)), null);

        var fallback = new ModPaths();
        asked = false;
        check("redrawing: another turn", fallback.Ask(ref asked, () => draw, () => null, default) == ModPaths.Step.Later, null);
        asked = false;
        check("still no tree: try the batch", fallback.Ask(ref asked, () => draw, () => throw new InvalidOperationException(), default) == ModPaths.Step.Ready, null);
        fallback.Match([File, Swap], (id, games, files) => {
            batches++;
            check("ask the draw's collection once for all files", id == temporary && games.SequenceEqual([ModPaths.Human]) && files.SequenceEqual([File, Swap]), id);
            return (0, ["race.pbd"], [["a.mtrl", Hand], [Body]]);
        });
        check("the batch supplies the missing names", batches == 1 && fallback.RaceFile == "race.pbd" && fallback.GamePath(File, 2, 201) == Hand, batches);

        var unknown = new ModPaths();
        asked = false;
        unknown.Ask(ref asked, () => ModPaths.Source.Of(1, 2, saved), () => tree, default);
        unknown.Match(["missing.mdl"], Batch);
        check("draw info for somebody else: use the tree, never that id", batches == 1 && unknown.GamePath(Swap, 1, 201) == Body, batches);
        var off = new ModPaths();
        asked = false;
        off.Ask(ref asked, () => default(ModPaths.Source), () => tree, default);
        off.Match([File], Batch);
        check("mods off: no tree or batch, the game's hand", !asked && batches == 1 && off.Hands([Hand], () => true, _ => "mod", default)?[0] == Hand, null);

        string[] hands = [Hand, Body];
        var theirs = paths.Hands(hands, () => true, game => game == Hand ? Hand : throw new InvalidOperationException(), default);
        check("a game path wins, a failed call keeps the collection's answer", theirs != null &&
            paths.HandFiles(hands, theirs, (_, _, _) => (0, ["other", "body"], [])).SequenceEqual([Hand, "body"]), null);
        check("a temporary id the batch can't find: the game's hand", paths.HandFiles([Hand], [""], (_, _, _) => (3, ["wrong"], []))[0] == Hand, null);
        check("a short answer is ignored", paths.HandFiles(hands, ["", ""], (_, _, _) => (0, ["wrong"], [])).SequenceEqual(hands), null);
        var calls = 0;
        check("another actor between hands: stop", paths.Hands(hands, () => calls == 0, game => { calls++; return game; }, default) == null && calls == 1, calls);
        asked = false;
        var present = true;
        check("gone during the tree call: throw its answer away", new ModPaths().Ask(ref asked, () => present ? draw : null,
            () => { present = false; return tree; }, default) == ModPaths.Step.Gone, null);
        asked = false;
        var stopped = new CancellationToken(true);
        check("unloading: no more calls", new ModPaths().Ask(ref asked, () => draw, () => tree, stopped) == ModPaths.Step.Gone && !asked &&
            paths.Hands(hands, () => true, game => game, stopped) == null, null);

        // Two races. Race 201 uses node 0, whose parent is node 1 (race 101).
        var pbd = new byte[44];
        void Put(int at, short value) => BitConverter.TryWriteBytes(pbd.AsSpan(at), value);
        Put(0, 2);
        Put(4, 101); Put(6, 1); Put(16, 201);
        Put(28, 1); Put(34, 1); Put(36, -1);
        check("the collection's race chain, nearest first", ModPaths.Lineage(201, pbd).SequenceEqual((ushort[])[201, 101]), null);
        check("short race file: only one's own", ModPaths.Lineage(201, pbd[..43]).SequenceEqual((ushort[])[201]), null);
    }
}
