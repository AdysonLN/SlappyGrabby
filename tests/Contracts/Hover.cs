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
        var root = new Ape.SkeletonInput(["root"], [-1], [new(default, Quaternion.Identity, Vector3.One)]);
        var draw = new Ape.Game.DrawSnapshot(201, [new(0, root), new(3, new([], [], []))],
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
        var cloud = Load(h, new Ape.BodyReader(_ => null).Open(input));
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
        var worn = new Ape.OutfitInput(201, [new(0, root)],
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
        Labels(h, glove, check);
        Surface(h, game, check);
        Ghost(h, game, glove, check);
        Mouth(h, check);
        Clothing(h, game, glove, check);
        Switch(h, who, check);
        Shaft(h, who, check);
        SharedModel(h, check);
    }

    private static void SharedModel(Headless h, Action<string, IReadOnlyList<string>, string> check) {
        const string upper = "j_f_ulip_a", lower = "j_f_dlip_a";
        // A shape brings the seam forward. The last point isn't in a triangle, and the eye has its own bone table.
        Vector3[] places = [new(0, 1, .01f), new(0, 1, .01f), new(-.02f, 1.01f, 0), new(-.02f, .99f, 0),
            new(.02f, 1.01f, 0), new(.02f, .99f, 0), new(.015f, 1.01f, 0), new(.015f, .99f, 0),
            new(0, 1, .02f), new(0, 1, .02f), Vector3.One];
        var weights = places.Select((_, i) => new[] { (i % 2 == 0 ? upper : lower, (byte)255) }).ToArray();
        weights[^1] = [("wing", 64), ("tail", 64), ("missing", 127)];
        var file = MadeFiles.Model(["lips"],
            new MadeFiles.Mesh("face", places, [.. places.Select(_ => Vector3.UnitZ)], weights,
                [new([0, 1, 2, 3, 4, 5, 6, 7, 2], 1)], [[(0, 8), (1, 9)]]),
            new MadeFiles.Mesh("eye", [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ], [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ],
                [[("eye", 255), ("unused", 0)]], [new([0, 1, 2])], Rigid: true));
        var reader = new Ape.BodyReader(path => path == "shared" ? file : null);
        var wrong = new List<string>();
        var shape = Headless.Kind("PropMouths")!.GetMethod("ShapeIn", Headless.Any)!;
        Vector3? Seam(uint mask, uint swaps, string path = "shared") => shape.Invoke(null, [reader, path, (mask, swaps), Vector3.UnitY, 1f]) is { } mouth
            ? (Vector3)Of(mouth, "Off")! : null;
        if(Seam(1, 0, "missing") != null) wrong.Add("missing face");
        if(Seam(0, 0) != null || Seam(1, 0) != new Vector3(0, 0, .01f) || Seam(1, 1) != new Vector3(0, 0, .02f)) wrong.Add("lip masks or seam");

        var read = (System.Threading.Tasks.Task<HashSet<string>?>)h.Call("ReadItemBones", reader, "shared")!;
        if(read.GetAwaiter().GetResult() is not { } names || !names.SetEquals([upper, lower, "wing", "tail", "missing", "eye", "unused"]))
            wrong.Add("worn item lost bone names");

        var cloud = Headless.New("CreatureSkins+CreatureCloud");
        var rest = (Dictionary<string, (Vector3, Quaternion, Vector3)>)Of(cloud, "Rest")!;
        foreach(var bone in new[] { "wing", "tail", "eye" }) rest[bone] = (default, Quaternion.Identity, Vector3.One);
        h.Call("LoadCreatureSkin", reader, cloud, new List<string> { "shared" });
        var points = (List<(Vector3 Spot, Vector3 Normal, int[] Bones, float[] Weights)>)Of(cloud, "Points")!;
        if(!((List<string>)Of(cloud, "Bones")!).SequenceEqual(["wing", "tail", "eye"]) || points.Count != 4 ||
           points[0].Spot != Vector3.One || points[0].Bones is not [0, 1] || points[0].Weights is not [.5f, .5f] ||
           points[1].Spot != Vector3.UnitX || points.Skip(1).Any(p => p.Normal != p.Spot || p.Bones is not [2] || p.Weights is not [1f]))
            wrong.Add("minion weights or rigid bone");
        if(reader.FilesRead != 1) wrong.Add($"{reader.FilesRead} decodes");
        check("a face, a worn toy and a minion share a decoded file", wrong, "masked lips, every bone and rigid points");
    }

    private static void Shaft(Headless h, nint who, Action<string, IReadOnlyList<string>, string> check) {
        const string bone = "iv_ochinko_a", tip = "iv_ochinko_b";
        const float radius = 1f / 64;
        // Twelve points each side of the median. The shape swaps in points that follow the bone by less than half.
        var points = Enumerable.Range(0, 48).Select(i => new Vector3((i % 2 == 0 ? 1 : -1) * (i < 12 ? radius / 2 : radius), 0, i / 32f)).ToArray();
        var weights = new (string, byte)[points.Length][];
        for(var i = 0; i < weights.Length; i++) weights[i] = i < 24 ? [(bone, 128), ("missing", 127)] : [(bone, 127), ("missing", 64), ("other", 64)];
        var file = MadeFiles.Model(["visible"], new MadeFiles.Mesh("body", points, [.. points.Select(_ => Vector3.UnitX)], weights,
            [new([.. Enumerable.Range(0, 24)], 1)], [[.. Enumerable.Range(0, 24).Select(i => (i, i + 24))]]));
        var pbd = MadeFiles.Races((101, -1, []), (201, 0, [(bone, Matrix4x4.CreateScale(2))]));
        var reads = 0;
        var reader = new Ape.BodyReader(path => { if(path != "body") return pbd; reads++; return file; });
        var rig = new Ape.SkeletonInput([bone, tip], [-1, 0], [new(default, Quaternion.Identity, Vector3.One), new(Vector3.UnitZ, Quaternion.Identity, Vector3.One)]);
        var chains = new List<(string[], Vector3[])> { (new[] { bone, tip }, new[] { Vector3.Zero, Vector3.UnitZ }) };
        var wrong = new List<string>();
        void Expect(string what, float want, params Ape.ModelSlot[] slots) {
            var input = new Ape.OutfitInput(201, [new(0, rig)], slots);
            foreach(var bind in new[] { false, true }) {
                var size = h.Call("Measure", reader, input, bind ? reader.Open(input) : null, chains)!;
                if(!Equals(Of(size, "Shown"), want > 0) || !Equals(Of(size, "Radius"), want)) wrong.Add($"{what}, bound {bind}: {size}");
            }
        }
        Ape.ModelSlot Slot(int slot, uint mask, uint shapes = 0, bool hidden = false) => new(slot, new("body", "c0101e0001_top.mdl", mask, shapes, hidden));
        Expect("ordinary", radius, Slot(1, 1));
        Expect("same file, second slot shown", radius, Slot(1, 0), Slot(2, 1));
        Expect("mesh hidden", 0, Slot(1, 0));
        Expect("slot hidden", 0, Slot(1, 1, hidden: true));
        Expect("raw weight below half", 0, Slot(1, 1, 1));
        if(reads != 1) wrong.Add($"{reads} reads");
        check("shaft alone and with skin: raw upper median, each slot's mask and shapes", wrong, "one read, same radius");

        wrong = new();
        Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
        var number = (uint)Headless.Kind("Presence")!.GetMethod("Number", Headless.Any)!.Invoke(null, [who])!;
        void Measured(uint whose, ulong content) => h.Put("measuredFrom", who, new object[] { h.Call("looks.Look", who, 123UL)!, radius, true, whose, content });
        void Redrawn() { h.Call("looks.Forget", who); h.Call("looks.Look", who, 123UL); }
        if(number == 0) wrong.Add("no number to tell them by");
        Measured(number, 0);
        if(!Equals(h.Call("MeasuredRadius", who), radius)) wrong.Add("no radius with body measurements off");
        Redrawn();
        if(!Equals(h.Call("MeasuredRadius", who), 0f)) wrong.Add("a radius measured from half their clothes kept over a redraw");
        Measured(number + 1, 5);
        Redrawn();
        if(!Equals(h.Call("MeasuredRadius", who), 0f)) wrong.Add("a replacement got its predecessor's radius");
        h.Call("ForgetMeasurements");
        h.Call("looks.Forget", who);
        check("a measured radius belongs to one person even at the same address", wrong, "forgotten");
    }

    private static void Clothing(Headless h, string top, string glove, Action<string, IReadOnlyList<string>, string> check) {
        static MadeFiles.Mesh Cloth(float z, uint mask, string material = "cloth") => new(material,
            [new(0, 0, z), new(.01f, 0, z), new(0, .01f, z)], [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ],
            [[("root", 255)], [("root", 255)], [("root", 255)]], [new([0, 1, 2], mask)]);
        var cuff = Cloth(.06f, 4) with { Parts = [new([0, 1, 2], 3), new([0, 1, 2], 4)] };
        var file = MadeFiles.Model(["atr_tv_a", "atrx_lining", "atrx_cuff", "skin"],
            Cloth(.03f, 1), Cloth(.12f, 2), cuff, Cloth(.14f, 8, "mt_c0201b0001_a"));
        var reader = new Ape.BodyReader(_ => file);
        var skeleton = new Ape.SkeletonInput(["root"], [-1], [new(default, Quaternion.Identity, Vector3.One)]);
        var outfit = reader.Open(new(201, [new(0, skeleton)], [new(1, new("shared", top, 1)), new(2, new("shared", glove, 12)),
            new(3, new("shared", null, 2, 0, true)), new(5, new("shared", null, 2))]));
        var wrong = new List<string>();
        var hit = h.Call("partialUndressing.FindPiece", outfit, Vector3.Zero, Vector3.UnitZ);
        if(hit is not ValueTuple<Ape.BoundSlot, uint> { Item1.Slot: 2, Item2: 4 } || reader.FilesRead != 1)
            wrong.Add($"picked {hit} after {reader.FilesRead} reads");
        var options = Headless.Kind("ModOptions")!;
        var model = outfit.Slots.Span[1].Model!;
        var pieces = options.GetMethod("WeighModel", Headless.Any)!.Invoke(null, [model, 4u, 12u, 'g'])!;
        var names = (List<string>)options.GetMethod("Switchable", Headless.Any)!.Invoke(null, [model, 4u, 'g'])!;
        if(names is not ["atrx_cuff"] || Of(pieces, "Pieces") is not uint[] other || other.Order().ToArray() is not [1, 2, 3])
            wrong.Add("the hidden lining and top must count, the cuff and skin mustn't");
        check("one file in two slots: pick the drawn cuff and weigh hidden pieces too", wrong, "one read");
    }

    private static void Switch(Headless h, nint who, Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var id = Guid.NewGuid();
        var (owner, drawing, assigned) = (who, id, id);
        // The stand-in has no model. Even with the same signature before and after a redraw, the turn changes.
        var look = h.Call("looks.Look", who, 0UL);
        var number = Headless.Kind("Presence")!.GetMethod("Number", Headless.Any)!.Invoke(null, [who]);
        var draw = Headless.New("SkinDraw", ("Actor", who), ("Number", number), ("Look", look));
        var part = Headless.New("PartialOption", ("Slot", 5), ("Mod", "coat"), ("ModName", "coat"), ("Group", "cuffs"), ("Option", "off"), ("On", true));
        var switched = new List<byte>();
        var choices = new Dictionary<string, List<string>> { ["cuffs"] = [] };
        Headless.Plugins(new() {
            ["GetEnabledState"] = _ => true,
            ["GetDrawObjectInfo"] = _ => (owner, (drawing, "")),
            ["GetCollectionForObject"] = _ => (true, true, (assigned, "")),
            ["GetCurrentModSettingsWithTemp"] = _ => (0, ((bool, int, Dictionary<string, List<string>>, bool, bool)?)(true, 0, choices, false, true)),
            ["QueryTemporaryModSettings"] = _ => (0, ((bool, bool, int, Dictionary<string, List<string>>)?)(false, true, 0, choices), "yourself"),
            ["ApplyPreset"] = args => {
                if(!id.Equals(args[0])) wrong.Add("switched another collection");
                var groups = (Dictionary<(Guid, string?), (Dictionary<(Guid, string?), byte>, bool)>)Of(args[2]!, "Item1")!;
                var state = groups[(Guid.Empty, "cuffs")].Item1[(Guid.Empty, "off")];
                switched.Add(state);
                choices = new() { ["cuffs"] = state == 3 ? ["off"] : [] };
                return 0;
            },
            ["RemoveAllTemporaryModSettings"] = _ => 0,
        });
        void Take() => h.Call("partialUndressing.SwitchPart", part, "you", draw, id);
        try {
            Take();
            assigned = Guid.NewGuid();
            h.Call("partialUndressing.PutPartsBack");
            if(switched is not [3, 2]) wrong.Add("the option didn't go on and back off in the original collection");
            Take();
            (assigned, owner) = (id, who + 1);
            Take();
            (owner, drawing) = (who, Guid.NewGuid());
            Take();
            drawing = id;
            draw = Headless.New("SkinDraw", ("Actor", who), ("Number", number), ("Look", h.Call("looks.Look", who, 0UL)));
            h.Call("looks.Forget", who);
            h.Call("looks.Look", who, 0UL);
            Take();
            var pending = Headless.New("PartialLookup", ("Draw", draw), ("Done", true));
            if(h.Call("partialUndressing.FinishPartial", pending, "you") is not true) wrong.Add("a redraw let the whole slot come off");
            if(switched.Count != 2) wrong.Add("a stale or ambiguous request switched a part");
        } finally { Headless.Plugins(null); h.Call("looks.Forget", who); }
        check("partial undress: apply, undo, changed assignment, temporary draw, wrong owner and redraw", wrong, "one switch and one undo");
    }

    internal static object Load(Headless h, Ape.Outfit outfit) {
        var cloud = Headless.New("SkinCloud", ("Outfit", outfit));
        h.Call("LoadSkin", cloud);
        return cloud;
    }

    internal static object[] Items(object it, string field) => ((System.Collections.IEnumerable)Of(it, field)!).Cast<object>().ToArray();

    private static void Labels(Headless h, string glove, Action<string, IReadOnlyList<string>, string> check) {
        static MadeFiles.Mesh Mesh(string material, float[] x, params string[] bones) => new(material,
            [.. x.Select(p => new Vector3(p, 0, 0))], [.. x.Select(_ => -Vector3.UnitZ)],
            [.. x.Select((_, i) => new[] { (bones[i % bones.Length], (byte)255) })], [new([.. Enumerable.Range(0, x.Length)])]);
        var coat = Mesh("coat", [0, .011f, .04f, .08f, .10f, .14f], "j_sebo_a", "j_kosi", "j_asi_b_l", "helper", "missing", "j_kosi");
        coat.Weights[0] = [("j_sebo_a", 93), ("j_kosi", 93), ("missing", 69)];  // a tie goes to the first
        coat.Weights[5] = [("missing", 150), ("j_kosi", 105)];   // dropping the missing weight too early would make this body skin
        string[] fingers = ["j_te_l", "j_hito_a_l", "j_naka_a_l", "j_kusu_a_l"];
        var palm = Mesh("glove", [.. Enumerable.Range(0, 81).Select(i => i * .001f)], fingers);
        palm.Weights[0] = [("j_te_l", 150), ("j_hito_a_l", 60), ("j_te_l", 45)];
        var file = MadeFiles.Model([], coat, Mesh("legs", [.2f, .23f, .26f], "j_asi_a_l"),
            Mesh("trim", [.3f, .301f, .302f], "j_asi_a_l"), Mesh("eye", [0, 1, 2], "j_kosi"),
            Mesh("hair", [0, 1, 2], "j_kao", "j_kosi", "missing"), Mesh("nail", [0, 1, 2], "j_te_l"), palm);
        string[] names = ["j_sebo_a", "j_kosi", "j_asi_b_l", "j_asi_a_l", "j_kao", "helper", .. fingers];
        var skeleton = new Ape.SkeletonInput(names, [.. names.Select(_ => -1)], [.. names.Select(_ => new Ape.BoneTransform(default, Quaternion.Identity, Vector3.One))]);
        var input = new Ape.OutfitInput(201, [new(0, skeleton)], [new(2, new("glove", glove))]);
        var cloud = Load(h, new Ape.BodyReader(_ => file).Open(input));

        var wrong = new List<string>();
        string Label(object label) => ((byte)Of(label, "Kind")!) switch {
            254 => "-", 255 => "cover", var k => $"{Enum.GetName(Headless.Kind("ZoneKind")!, (int)k)}/{Of(label, "Area")}"
        };
        var meshes = Items(cloud, "Meshes");
        var labels = meshes.SelectMany(m => Items(m, "Labels")).Select(Label).ToArray();
        string[] expected = ["Body/Back", "Body/None", "Skin/Legs", "cover", "-", "cover",
            "Thighs/None", "Thighs/None", "Thighs/None", "Skin/None", "Skin/None", "Skin/None", "Skin/Hair", "-", "-",
            .. Enumerable.Repeat("cover", 84)];
        if(!labels.SequenceEqual(expected) || meshes.Any(m => Of(m, "Slot") is not 2)) wrong.Add(string.Join(" ", labels));
        var points = Items(cloud, "Vertices");
        var kept = points.Select(p => $"{Of(p, "Kind")}/{Of(p, "Area")}").ToArray();
        if(!kept.SequenceEqual([expected[0], expected[2], expected[6], expected[7], expected[8]]) ||
            !points.Select(p => ((Vector3)Of(p, "Rest")!).X).SequenceEqual(new[] { 0f, .04f, .2f, .23f, .26f }))
            wrong.Add($"kept {string.Join(" ", kept)}");
        if(points.Length == 0 || (float[])Of(points[0], "Weights")! is not [.5f, .5f]) wrong.Add("surviving weights");
        var worn = (Dictionary<long, int[]>)Of(cloud, "Worn")!;
        if(!worn.ContainsKey((long)h.Call("CubeKey", coat.Positions[1], .01f)!)) wrong.Add("a thinned point lost its worn cube");
        if(!Items(cloud, "BoneNames").Cast<string>().SequenceEqual(names[..5])) wrong.Add("the cover numbered a bone or a candidate lost one");
        var hand = ((System.Collections.IEnumerable)Items(cloud, "Hand")[0]).Cast<object>().ToArray();
        if(!hand.Select(p => (string)Of(p, "Top")!).SequenceEqual(Enumerable.Range(0, 81).Select(i => fingers[i % 4])) ||
            (string[])Of(hand[0], "Bones")! is not ["j_te_l", "j_hito_a_l"]) wrong.Add("glove order, repeated bone or nails");
        check("labels survive thinning and thigh reassignment, only candidates number bones", wrong, $"{labels.Length} labels, {points.Length} points");

        // The two steps don't commute. Only the earlier one lists the hips.
        wrong = new();
        var pbd = MadeFiles.Races((101, -1, []), (201, 0, [("j_sebo_a", Matrix4x4.CreateTranslation(.01f, 0, 0)),
            ("j_kosi", Matrix4x4.CreateTranslation(.08f, 0, 0))]), (801, 1, [("j_sebo_a", Matrix4x4.CreateScale(2))]));
        var body = MadeFiles.Model([], Mesh("coat", [0, .1f, .2f], "j_sebo_a", "j_kosi", "j_asi_b_l"));
        var reader = new Ape.BodyReader(path => path == "coat" ? body : pbd);
        var old = h.Get("gameRaces");
        try {
            h["gameRaces"] = Activator.CreateInstance(Headless.Kind("SkinRaces")!, pbd);
            if(h.Call("BaseHandRaces", (ushort)801, null) is not ushort[] line || line is not [801, 201, 101])
                wrong.Add("the game's bare hand order");
            cloud = Load(h, reader.Open(new(801, input.Partials, [new(1, new("coat", "c0101e0001_top.mdl"), 101)])));
            var spots = Items(cloud, "Vertices").Select(p => (((Vector3)Of(p, "Rest")!).X, ((Vector3)Of(p, "WireRest")!).X)).ToArray();
            if(!spots.SequenceEqual(new[] { (.02f, .01f), (.1f, .1f + .08f), (.2f, .2f) })) wrong.Add(string.Join(" ", spots));
            Wire.Wave(h);
            var hold = ((Array)h.Get(Headless.OwnHands)!).GetValue(0)!;
            Headless.Set(hold, "ClickedCloud", cloud);
            Headless.Set(hold, "ClickedVertex", 1);
            using var sent = System.Text.Json.JsonDocument.Parse(Wire.Sent(h));
            if(sent.RootElement.GetProperty("d").GetProperty("h")[0].GetProperty("c")[0].GetSingle() != .18f) wrong.Add("click moved on the wire");
            var nearest = Headless.Kind("Arms")!.GetMethod("SkinNearest", Headless.Any)!;
            var spot = new Vector3(.182f, 0, 0);
            if(nearest.Invoke(null, [cloud, spot, -Vector3.UnitZ, true]) is not 1 ||
               nearest.Invoke(null, [cloud, spot, -Vector3.UnitZ, false]) is not 2) wrong.Add("the arm followed the wrong point");
            var point = Items(cloud, "Vertices")[1];
            var drawn = (Vector3)point.GetType().GetMethod("FromWire", Headless.Any)!.Invoke(point, [spot])!;
            var back = (Vector3)point.GetType().GetMethod("ToWire", Headless.Any)!.Invoke(point, [drawn])!;
            if(MathF.Abs(drawn.X - .102f) > 1e-6f || Vector3.Distance(back, spot) > 1e-6f) wrong.Add("the arm lost its offset");
            var anchors = Headless.Kind("KeptAnchors")!;
            var local = anchors.GetMethod("KeptAnchorOf", Headless.Any)!.Invoke(null, [cloud, 1]);
            var blob = Headless.New("KeptBlob", ("Anchor", local));
            var bytes = (byte[])h.Call("KeptSyncBlobBytes", blob, cloud)!;
            var received = h.Call("KeptSyncAnchor", spot, -Vector3.UnitZ, false, false);
            if(BitConverter.ToInt16(bytes, 3) != 1800 || anchors.GetMethod("KeptPlace", Headless.Any)!.Invoke(null, [cloud, received, null]) is not 1)
                wrong.Add("a kept spot moved on the wire");
        } finally { h["gameRaces"] = old; }
        check("a race change keeps the old spot beside the drawn point", wrong, "two steps, an unlisted bone and an unchanged point");
    }

    private static void Surface(Headless h, string game, Action<string, IReadOnlyList<string>, string> check) {
        // The second point is thinned, but still on the surface. The last triangle needs an unnumbered finger.
        Vector3[] places = [default, new(.008f, 0, 0), new(.064f, 0, 0), new(0, .064f, 0), new(.064f, .064f, 0), new(.1f, .032f, 0)];
        var file = MadeFiles.Model([], new MadeFiles.Mesh("cloth", places, [.. places.Select(_ => Vector3.UnitZ)],
            [.. places.Select((_, i) => new[] { (i == 5 ? "j_te_l" : "j_sebo_a", (byte)255) })],
            [new([0, 1, 3, 1, 2, 3, 2, 4, 3, 2, 5, 4])]));
        var reader = new Ape.BodyReader(_ => file);
        var rest = new Ape.BoneTransform(default, Quaternion.Identity, Vector3.One);
        var input = new Ape.OutfitInput(201, [new(0, new(["j_sebo_a", "j_te_l"], [-1, 0], [rest, rest]))], [new(1, new("cloth", game))]);
        var outfit = reader.Open(input);
        var reads = (int)h.Get("skinReads")!;
        var cloud = Load(h, outfit);
        var wrong = new List<string>();
        var labels = Of(cloud, "Meshes");
        var body = outfit.Body;
        var picture = h.Call("InspectOutfit", outfit, input, Ape.OutfitAnswer.Ready(new(123, 0), outfit).Version, default(Ape.Game.LiveTimes));
        if(picture == null || Of(picture, "Body") != body || outfit.Measures.Shape != body.Shape() || Ape.HitSurface.From(body) == null)
            wrong.Add("body view, measures or hits");
        h.Call("WornGhost", cloud);
        if(h.Call("partialUndressing.FindPiece", outfit, Vector3.Zero, Vector3.UnitZ) is not ValueTuple<Ape.BoundSlot, uint> { Item1.Slot: 1 })
            wrong.Add("no cloth on the skin");
        var shaft = h.Call("Measure", reader, input, outfit, new List<(string[], Vector3[])>())!;
        if(Of(shaft, "Shown") is not false) wrong.Add("a shaft on an empty chain");
        object? previous = null;
        for(var pass = 0; pass < 2; pass++) {
            var result = h.Call("BuildSurface", cloud)!;
            if(Of(result, "Item1") is not { } built) { wrong.Add($"{Of(result, "Item2")}"); break; }
            if(Of(cloud, "Surface") != null) wrong.Add("the worker published the surface");
            Headless.Set(cloud, "Built", built);
            var mesh = Of(built, "Mesh")!;
            var pick = Of(built, "Pick")!;
            var reverse = (int[])Of(built, "PointToSurface")!;
            var points = (int[])Of(mesh, "Point")!;
            if(mesh == previous || Of(cloud, "Surface") != mesh || Of(pick, "Mesh") != mesh || Of(Of(built, "Landing")!, "Mesh") != mesh ||
                points is not [0, 0, 2, 1, 3] || reverse is not [0, 3, 2, 4]) { wrong.Add("surface or point order"); break; }
            Headless.Set(pick, "Cloud", cloud);
            Array.Fill((bool[])Of(pick, "Near")!, true);
            Array.Fill((bool[])Of(pick, "Ok")!, true);
            Array.Fill((float[])Of(pick, "Depth")!, 1f);
            var screen = (Vector2[])Of(pick, "Screen")!;
            var positions = (Vector3[])Of(mesh, "Rest")!;
            for(var i = 0; i < screen.Length; i++) screen[i] = new Vector2(positions[i].X, positions[i].Y) * 1000;
            foreach(var (x, y, expected) in new[] { (2, 2, 0), (50, 4, 1), (4, 50, 2), (56, 60, 3), (80, 32, -1) }) {
                object?[] at = [pick, new Vector2(x, y), 0, null, null, null];
                var corner = h.Call("SurfaceHitAt", at) is true ? (int)h.Call("SurfaceCorner", pick, at[3], at[4])! : -1;
                if((corner >= 0 ? points[corner] : -1) != expected) wrong.Add($"pick {x},{y}");
            }
            for(var i = 0; i < reverse.Length; i++) {
                object?[] anchor = [mesh, reverse[i], null, null];
                if(h.Call("CornerOf", anchor) is not true || !Equals(mesh.GetType().GetMethod("RestAt")!.Invoke(mesh, [anchor[2], anchor[3]]),
                    Of(Items(cloud, "Vertices")[i], "Rest"))) wrong.Add($"anchor {i}");
            }
            h.Call("DropSurface", cloud, "idle");
            previous = mesh;
        }
        if(reader.FilesRead != 1 || !Equals(h.Get("skinReads"), reads + 1) || Of(cloud, "Meshes") != labels || Of(cloud, "Built") != null)
            wrong.Add("the surface kept its scratch or read the skin again");
        check("one reading through the window, measures, hits, ghosts, clothing and surface eviction", wrong, "same picks and landing corners twice");
    }

    private static void Ghost(Headless h, string top, string glove, Action<string, IReadOnlyList<string>, string> check) {
        string[] fingers = ["j_te_l", "j_hito_b_l", "j_naka_b_l", "j_kusu_b_l", "j_ko_b_l", "j_te_l"];
        string[] names = [.. fingers[..5], "j_naka_a_l", "j_ude_b_l", "j_ude_a_l", "j_asi_a_l", "j_asi_b_l", "j_asi_d_l"];
        Vector3[] at = [default, default, default, default, default, new(.05f, 0, 0), new(-.25f, 0, 0), new(-.5f, 0, 0),
            new(0, .9f, 0), new(0, .5f, 0), new(0, .1f, 0)];
        var skeleton = new Ape.SkeletonInput(names, [.. names.Select(_ => -1)], [.. at.Select(p => new Ape.BoneTransform(p, Quaternion.Identity, Vector3.One))]);
        MadeFiles.Mesh Piece(Vector3 start, uint mask, params string[] bones) {
            var places = bones.Select((_, i) => start + new Vector3(i % 3 == 1 ? .01f : 0, i % 3 == 2 ? .01f : 0, i / 3 * .01f)).ToArray();
            return new("cloth", places, [.. places.Select(_ => Vector3.UnitZ)], [.. bones.Select(b => new[] { (b, (byte)255) })],
                [new([.. Enumerable.Range(0, bones.Length)], mask)]);
        }
        var file = MadeFiles.Model(["a", "b"], Piece(new(.02f, 0, 0), 1, fingers), Piece(new(.04f, 0, 0), 2, fingers),
            Piece(at[6], 1, names[6], names[6], names[6]), Piece(at[9], 1, names[9], names[9], names[9]),
            Piece(at[10], 1, names[10], names[10], names[10]));
        var reader = new Ape.BodyReader(_ => file);
        var input = new Ape.OutfitInput(201, [new(0, skeleton)], [new(1, new("shared", top, 1)), new(2, new("shared", glove, 2))]);
        var cloud = Load(h, reader.Open(input));
        Headless.Set(cloud, "Input", input);
        var wrong = new List<string>();
        var read = h.Get("skinReads");
        var ghost = h.Call("WornGhost", cloud)!;
        object[] Left(object result, string part) => ((Array)Items(result, part)[0]).Cast<object>().ToArray();
        foreach(var (part, start) in new[] { ("Hand", new Vector3(.04f, 0, 0)), ("Elbow", at[6]), ("Knee", at[9]), ("Foot", at[10]) }) {
            var meshes = Left(ghost, part);
            if(meshes.Length != 1 || !Equals(Of(Items(meshes[0], "Vertices")[0], "Rest"), start) ||
                !((int[])Of(meshes[0], "Indices")!).SequenceEqual(Enumerable.Range(0, part == "Hand" ? 6 : 3))) wrong.Add(part);
        }
        var files = Array.CreateInstance(Headless.Kind("BaseHandFile")!, 1);
        files.SetValue(Activator.CreateInstance(files.GetType().GetElementType()!, glove, "shared", (ushort)201), 0);
        var bare = Headless.New("SkinCloud+GhostMeshes");
        h.Call("LoadBaseGhostHands", cloud, bare, reader, files, Headless.New("WornLooks+Files"));
        if(Left(bare, "Hand").Length != 2 || reader.FilesRead != 1 || !Equals(h.Get("skinReads"), read) || Left(Of(cloud, "Ghosts")!, "Hand").Length != 0)
            wrong.Add("base masks, second reading or early publication");
        check("one file for the worn glove, joint bands and unmasked bare hand", wrong, "one decode, one skin");
    }

    private static void Mouth(Headless h, Action<string, IReadOnlyList<string>, string> check) {
        const string lip = "j_f_lip_a", tongue = "j_f_bero_03";
        var rest = new Ape.BoneTransform(default, Quaternion.Identity, Vector3.One * 2);
        var skeleton = new Ape.SkeletonInput([lip, tongue], [-1, -1], [rest, rest]);
        var pbd = MadeFiles.Races((101, -1, []), (201, 0, [(lip, Matrix4x4.CreateTranslation(.01f, 0, 0))]),
            (801, 1, [(lip, Matrix4x4.CreateScale(2))]));
        var file = MadeFiles.Model(["hide"], new MadeFiles.Mesh("tongue",
            [new(0, 1, 0), new(.02f, 1, 0), new(0, 1.02f, 0), new(0, 1, .1f), new(.02f, 1, .1f), new(0, 1.02f, .1f)],
            [.. Enumerable.Repeat(Vector3.UnitZ, 6)], [[(lip, 255)], [(lip, 255)], [(lip, 255)], [(tongue, 255)], [(tongue, 255)], [(tongue, 255)]],
            [new([0, 1, 2]), new([0, 2, 1], 1), new([3, 4, 5])]));
        var reader = new Ape.BodyReader(path => path == "face" ? file : pbd);
        var old = h.Get("gameRaces");
        var wrong = new List<string>();
        try {
            h["gameRaces"] = Activator.CreateInstance(Headless.Kind("SkinRaces")!, pbd);
            var cloud = Load(h, reader.Open(new(801, [new(0, skeleton)], [new(10, new("face", "c0101f0001_fac.mdl", 0), 101)])));
            var lips = Of(cloud, "Lip")!;
            var first = Items(lips, "Points")[0];
            if(Items(lips, "Triangles").Length != 1 || Items(Of(cloud, "Tongue")!, "Triangles").Length != 1 ||
               !Equals(Of(first, "Rest"), new Vector3(.02f, 2, 0)) || !Equals(Items(first, "Locals")[0], new Vector3(.01f, 1, 0))) wrong.Add("mask or rest scale");
            var saved = new Vector3(.02f, 2.01f, 0);
            var hit = Headless.Kind("DroolMesh")!.GetMethod("ResolveDroolHit", Headless.Any)!.Invoke(null, [lips, saved])!;
            var back = (Vector3)hit.GetType().GetMethod("Rest")!.Invoke(hit, [lips])!;
            if(Vector3.Distance((Vector3)Of(hit, "Blend")!, new(.5f, .25f, .25f)) > .0001f || Vector3.Distance(back, saved) > 1e-6f)
                wrong.Add("the saved spot moved");
        } finally { h["gameRaces"] = old; }
        check("one mouth mesh keeps both surfaces and the old spot inside a triangle", wrong, "two race steps");
    }

    // The same folder as APE's races check. Count the spots somebody could actually pick.
    private sealed record Skeleton(string[] Bones, int[] Parents, float[][] Reference);
    private sealed record Sheet(ushort Race, Skeleton[] Skeletons, Ape.ModelInput[] Models);

    internal static void RaceSpots(string folder, Action<string, IReadOnlyList<string>, string> check) {
        var h = Wire.Start();
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(folder, "files", path));
        var reader = new Ape.BodyReader(Read);
        var settings = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var old = h.Get("gameRaces");
        try {
            h["gameRaces"] = Activator.CreateInstance(Headless.Kind("SkinRaces")!, Read("chara/xls/boneDeformer/human.pbd"));
            var moved = 0;
            foreach(var suit in new[] { "vanilla", "mens" })
                for(var race = 101; race <= 1801; race += 100) {
                    var name = $"{suit}_c{race:0000}";
                    var data = File.ReadAllText(Path.Combine(folder, name + ".json"));
                    var sheet = System.Text.Json.JsonSerializer.Deserialize<Sheet>(data, settings)!;
                    var partials = sheet.Skeletons.Select((s, i) => new Ape.CapturedPartial(i, new(s.Bones, s.Parents,
                        [.. s.Reference.Select(r => new Ape.BoneTransform(new(r[0], r[1], r[2]), new(r[3], r[4], r[5], r[6]), new(r[7], r[8], r[9])))])));
                    var slots = sheet.Models.Select((m, i) => new Ape.ModelSlot(i, m));
                    var outfit = reader.Open(new(sheet.Race, [.. partials], [.. slots]));
                    var cloud = Load(h, outfit);
                    var mm = Items(cloud, "Vertices").Select(p => 1000 * Vector3.Distance((Vector3)Of(p, "Rest")!, (Vector3)Of(p, "WireRest")!)).ToArray();
                    var over = mm.Count(d => d > 1);
                    moved += over;
                    var wrong = new List<string>();
                    if(sheet.Race != race || outfit.Slots.ToArray().Any(s => !s.Input.Hidden && s.Model == null)) wrong.Add("wrong race or missing file");
                    if(mm.Length == 0 || !mm.All(float.IsFinite)) wrong.Add("missing or invalid spots");
                    check(name, wrong, $"{over}/{mm.Length} over 1 mm, furthest {mm.DefaultIfEmpty().Max():F3} mm");
                }
            if(moved == 0) check("race steps", ["no spot moved by more than 1 mm across all outfits"], "");
        } finally { h["gameRaces"] = old; }
    }

    internal static object? Of(object it, string name) => it.GetType().GetProperty(name, Headless.Any)?.GetValue(it) ?? Headless.Field(it.GetType(), name)?.GetValue(it);
}
