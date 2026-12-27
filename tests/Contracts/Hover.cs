using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy.Tests;

/// <summary>The bare hands' models in their order, and what the reader does with a file's game path.</summary>
internal static class Hover {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        ushort[] races = [1801, 201];
        var models = (string[])h.Call("BaseHandModels", races)!;
        const string modGlove = @"D:\mods\glove.mdl", modTop = @"D:\mods\top.mdl";
        var inPlace = (string[])models.Clone();
        (inPlace[2], inPlace[4], inPlace[1]) = (modTop, modGlove, models[1].ToUpperInvariant());   // (the last: the game's own, written another way)
        var tried = ((Array)h.Call("BaseHandFiles", races, models, inPlace)!).Cast<object>().Select(f => $"{Of(f, "Race")} {Of(f, "GamePath")} {Of(f, "File")}").ToArray();
        string E(string race, string part) => $"chara/equipment/e0000/model/c{race}e0000_{part}.mdl";
        string B(string race) => $"chara/human/c{race}/obj/body/b0001/model/c{race}b0001_glv.mdl";
        string[] wanted = [
            $"1801 {E("1801", "top")} {modTop}", $"1801 {E("1801", "glv")} {E("1801", "glv")}", $"1801 {B("1801")} {B("1801")}",
            $"201 {E("0201", "glv")} {modGlove}", $"201 {E("0201", "glv")} {E("0201", "glv")}", $"201 {B("0201")} {B("0201")}",
        ];
        if(!tried.SequenceEqual(wanted)) wrong.AddRange(tried);
        check("the bare hands' models are tried in their order", wrong, $"{wanted.Length} files");

        // (the path lookup is covered by FilesAhead, publication by SkinKeeper)
        wrong = new();
        const string file = @"Z:\no such\0a1b2c.mdl", game = "chara/equipment/e0436/model/c0201e0436_top.mdl";
        var cloud = Headless.New("SkinCloud", ("Race", (ushort)201));
        var paths = (Dictionary<string, string>)Of(cloud, "GamePaths")!;
        paths[file] = game;
        h.Call("LoadSkin", cloud, new List<string> { file }, paths, Array.CreateInstance(Headless.Kind("BaseHandFile")!, 0), null);
        if(Of(cloud, "Done") is true) wrong.Add("given out before the tick checked the draw");
        if(!((string)Of(cloud, "Note")!).Contains("0a1b2c.mdl (as c0201e0436_top.mdl)")) wrong.Add($"its note: {Of(cloud, "Note")}");
        check("the worker uses the game path and leaves publication to the tick", wrong, "so it is");
    }

    private static object? Of(object it, string name) => it.GetType().GetProperty(name, Headless.Any)?.GetValue(it) ?? Headless.Field(it.GetType(), name)?.GetValue(it);
}
