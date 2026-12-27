using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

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
        var glove = E("0201", "glv");
        var draw = new Ape.Game.DrawSnapshot(201, [new(0, new([], [], [])), new(3, new([], [], []))],
            [new(1, file, 1, 2, false), new(2, file, 4, 8, false), new(4, "hidden.mdl", 16, 32, true)], 123);
        var paths = Headless.New("ModPaths");
        ((Dictionary<string, List<string>>)Of(paths, "models")!)[file.Replace('\\', '/')] = [glove, game];
        var input = (Ape.OutfitInput)h.Call("OutfitOf", draw, paths)!;
        if(input.Slots is not [
            { Slot: 1, Model: { File: file, Attributes: 1, Shapes: 2, GamePath: game } },
            { Slot: 2, Model: { File: file, Attributes: 4, Shapes: 8 } },
            { Slot: 4, Model.Hidden: true }
        ] || input.Slots[1].Model.GamePath != glove || input.Partials is not [{ Ordinal: 0 }, { Ordinal: 3 }]) wrong.Add("slots or partials lost");
        check("one file worn twice keeps both game paths and both masks", wrong, "three slots, two partials");

        wrong = new();
        var cloud = Headless.New("SkinCloud", ("Race", (ushort)201));
        h.Call("LoadSkin", cloud, input, Array.CreateInstance(Headless.Kind("BaseHandFile")!, 0), null);
        if(Of(cloud, "Done") is true) wrong.Add("given out before the frame checked the draw");
        var note = (string)Of(cloud, "Note")!;
        if(!note.Contains("0a1b2c.mdl (as c0201e0436_top.mdl)") || !note.Contains("0a1b2c.mdl (as c0201e0000_glv.mdl)") ||
            note.Contains("hidden.mdl")) wrong.Add($"its note: {note}");
        check("the worker uses the game path and leaves publication to the frame", wrong, "so it is");

        wrong = new();
        h.Setting("MeasuredSpots", false);
        h.Call("MeasuredDrop");
        var who = ((Dalamud.Game.ClientState.Objects.Types.IGameObject)h.Call("SelfActor")!).Address;
        var inspector = Headless.New("Inspector");
        inspector.GetType().GetMethod("Update", Headless.Any)!.Invoke(inspector, [who]);
        if(h.Call("SkinBeingRead", who) is not true || h.Get("measuredCrowd") != null) wrong.Add("the window didn't ask for just the skin");
        h.Call("SkinGone", who);

        var triangle = MadeFiles.Model([], new MadeFiles.Mesh("cloth", [Vector3.Zero, Vector3.UnitX, Vector3.UnitY],
            [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], [[("root", 255)], [("root", 255)], [("root", 255)]], [new([0, 1, 2])]));
        var reader = new Ape.BodyReader(_ => triangle);
        var worn = new Ape.OutfitInput(201, [new(0, new(["root"], [-1], [new(default, Quaternion.Identity, Vector3.One)]))],
            [new(1, new("0", game)), new(2, new("0", glove, 4, 8, true))]);
        var outfit = reader.Open(worn);
        object? Inspect(ulong signature, ulong files = 0) => h.Call("InspectOutfit", outfit, worn,
            Ape.OutfitAnswer.Ready(new(signature, files), outfit).Version, default(Ape.Game.LiveTimes));
        var first = Inspect(123)!;
        var other = Inspect(456)!;
        if(reader.FilesRead != 1 || Of(first, "Body") != outfit.Body || Of(other, "Body") != outfit.Body ||
           Of(first, "Surface") is not Ape.SurfaceMesh { TriCount: 1 }) wrong.Add("the window didn't share the drawn triangle");
        if(Of(first, "Pose") is not Ape.Game.LivePose { Bones.Length: 1 } pose || Of(other, "Pose") == pose)
            wrong.Add("each draw needs its own pose");
        if(Inspect(123, 1) != null) wrong.Add("an old file revision was shown");
        check("body view with measurements off: one decode for two draws of the same outfit", wrong, $"{reader.FilesRead} file");
    }

    private static object? Of(object it, string name) => it.GetType().GetProperty(name, Headless.Any)?.GetValue(it) ?? Headless.Field(it.GetType(), name)?.GetValue(it);
}
