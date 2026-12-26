using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy.Tests;

/// <summary>What the first look of the mouse reads: the bare hands' models, tried in the order they always were - and what's asked of
/// Penumbra for them and for a mod's files, asked once and not on the thread that looks.</summary>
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

        // (a mod's file nobody can read: what's left is the asking)
        wrong = new();
        const string file = @"Z:\no such\0a1b2c.mdl", game = "chara/equipment/e0436/model/c0201e0436_top.mdl";
        var cloud = Headless.New("SkinCloud", ("Race", (ushort)201));
        var calls = 0;
        Func<string[], string[], (int, string[], string[][])> answer = (g, f) => { calls++; return (0, g, f.Select(_ => new[] { game }).ToArray()); };
        var asks = Delegate.CreateDelegate(Headless.Dll.GetType("GrabbySlappy.ModPaths+Collection", true)!, answer.Target, answer.Method);
        h.Call("ReadSkin", (nint)0, 0, asks, false, cloud, new List<string> { file, "chara/a/game/file.mdl" }, true);
        var paths = (Dictionary<string, string>)Of(cloud, "GamePaths")!;
        if(calls != 1) wrong.Add($"asked {calls} times");
        if(paths.Count != 1 || paths.GetValueOrDefault(file) != game) wrong.Add($"the file stands in for {string.Join(", ", paths)}");
        if(Of(cloud, "Done") is not true) wrong.Add("never done");
        if(!((string)Of(cloud, "Note")!).Contains("0a1b2c.mdl (as c0201e0436_top.mdl)")) wrong.Add($"its note: {Of(cloud, "Note")}");
        // (gone before anybody could be asked: done all the same, and read again if asked for)
        cloud = Headless.New("SkinCloud", ("Race", (ushort)201), ("Signature", "as they were"));
        h.Call("ReadSkin", (nint)0, 0, null, false, cloud, new List<string> { file }, false);
        if(Of(cloud, "Done") is not true || Of(cloud, "Signature") is not "") wrong.Add("gone meanwhile: not done, or not to be read again");
        check("Penumbra is asked once for all of someone's files", wrong, "so it is");
    }

    private static object? Of(object it, string name) => it.GetType().GetProperty(name, Headless.Any)?.GetValue(it) ?? Headless.Field(it.GetType(), name)?.GetValue(it);
}
