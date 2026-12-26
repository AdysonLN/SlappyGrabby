using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace GrabbySlappy.Tests;

/// <summary>A stand-in's look: its files are written while the game goes on, then given to Penumbra. A look tuned is written again, by another name.</summary>
internal static class Looks {
    private const string Material = "chara/monster/m8146/obj/body/b0001/material/v0001/mt_m8146b0001_a.mtrl", Model = "chara/monster/m8146/obj/body/b0001/model/m8146b0001.mdl";

    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var given = new List<Dictionary<string, string>>();
        var refuse = false;
        Headless.Plugins(new() {
            ["CreateTemporaryCollection"] = _ => (0, Guid.NewGuid()),
            ["AddTemporaryMod"] = args => { given.Add((Dictionary<string, string>)args[2]!); return refuse ? 1 : 0; },
            ["RemoveTemporaryMod"] = _ => 0, ["DeleteTemporaryCollection"] = _ => 0,
        });
        var h = Wire.Start();
        var me = Headless.Someone("Testa Probe", 0, default);
        Headless.Around(me);
        void Is(string what, object? now, object? wanted) { if(!Equals(now, wanted)) wrong.Add($"{what}: {now ?? "nothing"}, not {wanted ?? "nothing"}"); }
        object? Till(Func<object?> ask) { for(var from = Stopwatch.StartNew(); from.ElapsedMilliseconds < 5000; Thread.Sleep(2)) if(ask() is { } there) return there; return null; }
        string? Name(string game) => given[^1].TryGetValue(game, out var file) ? Path.GetFileName(file) : null;
        Func<string, bool> none = _ => false;   // (nothing's drawn with any)
        float Left() => (float)h.Call("standInLooks.Left", me.Address, "silver")!;
        var wantedAt = (IDictionary)h.Get("standInLooks.wantedAt")!;
        var frame = DateTime.UtcNow;
        object? Ask(string skin, nint pays = 0) {
            h.Call("standInLooks.WantedNow", skin, frame);
            return h.Call("standInLooks.Prepare", skin, none, frame, pays);
        }

        Is("asked the first time", Ask("leather/gold", me.Address), null);
        Is("...no collection yet, no time kept", wantedAt.Count, 0);
        Is("...one new look less", MathF.Round(Left()), 7f);
        Is("...there", Till(() => Ask("leather/gold", me.Address)), true);
        Is("...kept from this frame", wantedAt["leather/gold"], frame);
        Is("...still one less", MathF.Round(Left()), 7f);
        Is("...given once", given.Count, 1);
        Is("...its material", Name(Material), "skin_leather_gold_1.mtrl");
        Is("...its model", Name(Model), "m8146b0001_leather.mdl");
        if(given[0].Values.Any(f => !File.Exists(f) || new FileInfo(f).Length == 0)) wrong.Add("a file that isn't there");
        frame = frame.AddSeconds(1);
        Is("asked again", Ask("leather/gold", me.Address), true);
        Is("...the latest request counts", wantedAt["leather/gold"], frame);

        for(var tuned = 2; tuned <= 3; tuned++) {
            h.Call("propModels.SkinTuned", "gold");
            Is($"tuned, {tuned}: nothing given yet", given.Count, tuned - 1);
            Till(() => { h.Call("standInLooks.Refresh", (Action<string>)(_ => { })); return given.Count == tuned ? true : null; });
            Is("...given", given.Count, tuned);
            Is("...by another name", Name(Material), $"skin_leather_gold_{tuned}.mtrl");
            Is("...the one before still there", File.Exists(given[^2][Material]), true);
        }
        Is("...the first gone", File.Exists(given[0][Material]), false);

        refuse = true;
        Is("Penumbra doesn't take it", Till(() => Ask("copper")), false);
        Is("...asked again at once", Ask("copper"), false);
        Is("...no time kept for a refused collection", wantedAt.Contains("copper"), false);
        Headless.Plugins(null);
        check("a stand-in's look is written while the game goes on", wrong, "so it is");
    }
}
