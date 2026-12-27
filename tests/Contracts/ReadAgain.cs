using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace GrabbySlappy.Tests;

/// <summary>Your skin read again while a hand rests on it: the hold still has the reading it was clicked on.</summary>
internal static unsafe class ReadAgain {
    [UnmanagedCallersOnly] private static nint Person() => (nint)FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase;

    /// <summary>Something drawn at that address: a character with five gear slots, no model or skeleton to look at.</summary>
    private static CharacterBase* Drawn() {
        const int Size = 0x4000;
        var memory = (nint*)NativeMemory.AllocZeroed(Size);
        var table = memory + Size / sizeof(nint) / 2;
        for(var i = 0; i < Size / sizeof(nint) / 2; i++) table[i] = (nint)(delegate* unmanaged<nint>)&Person;
        *memory = (nint)table;
        var body = (CharacterBase*)memory;
        body->SlotCount = 5;
        body->Models = (FFXIVClientStructs.FFXIV.Client.Graphics.Render.Model**)NativeMemory.AllocZeroed((nuint)(5 * sizeof(nint)));
        return body;
    }

    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        h.Setting("PartialUndress", true);
        var who = ((Dalamud.Game.ClientState.Objects.Types.IGameObject)h.Call("SelfActor")!).Address;
        var root = Directory.CreateTempSubdirectory("slappy-undress-").FullName;
        var body = Drawn();
        ((GameObject*)who)->DrawObject = (DrawObject*)body;
        try {
            Directory.CreateDirectory(Path.Combine(root, "coat"));
            File.WriteAllText(Path.Combine(root, "coat", "meta.json"), """
                {"Name":"coat","Groups":[{"Name":"parts","Type":"Imc","Identifier":{"ObjectType":"Equipment","EquipSlot":"Body","PrimaryId":0,"Variant":0},
                "DefaultEntry":{"AttributeMask":1},"Options":[{"Name":"cape off","AttributeMask":1}]}]}
                """);
            var id = Guid.NewGuid();
            var (parts, whole) = (0, 0);
            var choices = new Dictionary<string, List<string>> { ["parts"] = [] };
            Headless.Plugins(new() {
                ["GetEnabledState"] = _ => true,
                ["GetDrawObjectInfo"] = _ => (who, (id, "")),
                ["GetCollectionForObject"] = _ => (true, true, (id, "")),
                ["GetAllModSettings"] = _ => (0, new Dictionary<string, (bool, int, Dictionary<string, List<string>>, bool, bool)> { ["coat"] = (true, 0, choices, false, false) }),
                ["GetModDirectory"] = _ => root,
                ["GetCurrentModSettingsWithTemp"] = _ => (0, ((bool, int, Dictionary<string, List<string>>, bool, bool)?)(true, 0, choices, false, true)),
                ["QueryTemporaryModSettings"] = _ => (0, ((bool, bool, int, Dictionary<string, List<string>>)?)null, ""),
                ["ApplyPreset"] = _ => { parts++; choices = new() { ["parts"] = ["cape off"] }; return 0; },
                ["RemoveTemporaryModSettings"] = _ => 0,
                ["SetItem"] = _ => { whole++; return 0; },
            });

            // a back, and a cape 3 cm behind it that the mod can hide
            Vector3[] places = [.. new[] { 0f, -.03f }.SelectMany(z => new Vector3[] { new(0, 1.2f, z), new(.012f, 1.2f, z), new(0, 1.212f, z) })];
            var file = MadeFiles.Model(["atr_tv_a"], new MadeFiles.Mesh("cloth", places, [.. places.Select(_ => -Vector3.UnitZ)],
                [.. places.Select(_ => new[] { ("j_sebo_a", (byte)255) })], [new([0, 1, 2]), new([3, 4, 5], 1)]));
            var skeleton = new Ape.SkeletonInput(["j_sebo_a"], [-1], [new(default, Quaternion.Identity, Vector3.One)]);
            var input = new Ape.OutfitInput(201, [new(0, skeleton)], [new(1, new("coat", "chara/equipment/e0000/model/c0201e0000_top.mdl", 1))]);
            var reader = new Ape.BodyReader(path => path == "coat" ? file : null);
            var number = Headless.Kind("Presence")!.GetMethod("Number", Headless.Any)!.Invoke(null, [who]);
            var kept = (IDictionary)Headless.Field(h.Get("skins")!.GetType(), "there")!.GetValue(h.Get("skins"))!;
            var from = Activator.CreateInstance(Headless.Kind("ModPaths+Source")!, true, id);
            object Read() {
                var cloud = Hover.Load(h, reader.Open(input));
                foreach(var (field, value) in new (string, object?)[] { ("Input", input), ("Draw", h.Call("looks.Look", who, 0UL)), ("Collection", from), ("Number", number), ("Done", true) })
                    Headless.Set(cloud, field, value);
                return cloud;
            }

            var first = Read();
            kept[who] = first;
            var points = Hover.Items(first, "Vertices");
            var cape = Array.FindIndex(points, p => ((Vector3)Hover.Of(p, "Rest")!).Z < -.02f);
            if(cape < 0) wrong.Add("no point on the cape");
            var hold = Headless.New("HandHold", ("Actor", who), ("Zone", Wire.Zone("Skin")), ("ClickedCloud", first), ("ClickedVertex", cape));
            var remote = ((IDictionary)h.Get("remotes")!)[Wire.PalUid]!;
            Headless.HandItems(remote).SetValue(hold, 0);

            bool Waits() => (bool)h.Call("PartialWaiting", remote, who)!;
            void Ask(double ago = 0) { Headless.Set(remote, "UndressWanted", 4); Headless.Set(remote, "UndressAskedAt", DateTime.UtcNow.AddSeconds(-ago)); }
            string? Found() {
                for(var clock = Stopwatch.StartNew(); Waits() && clock.ElapsedMilliseconds < 2500;) Thread.Sleep(5);
                return h.Call("PartialFor", remote) is { } part ? (string)Hover.Of(part, "Option")! : null;
            }
            Ask();
            if(Found() != "cape off") wrong.Add("their first ask: the cape's option not found");

            kept.Remove(who);
            Ask();
            if(!Waits() || !Waits()) wrong.Add("asked while your skin is read again: the whole top at once");
            kept[who] = Read();
            if(Found() != "cape off") wrong.Add("...and read: the whole top");
            Ask();
            if(Found() != "cape off") wrong.Add("asked again without moving: the whole top");
            kept.Remove(who);
            Ask(ago: 3.1);
            if(Waits() || Found() != null) wrong.Add("still waiting after three seconds");

            // your own key, by the same hand
            var start = (Delegate)Hover.Of(Hover.Of(h.Its("undressControls"), "parts") ?? Headless.Field(h.Its("undressControls").GetType(), "<parts>P")!.GetValue(h.Its("undressControls"))!, "Start")!;
            void Press() { if(start.DynamicInvoke(4, hold) is not true) h.Call("undressing.TakeOff", 4, "you"); }
            void Frames() { for(var i = 0; i < 100 && parts + whole == 0; i++) { h.Call("UpdatePartialUndress"); Thread.Sleep(5); } }
            Press();
            h.Call("UpdatePartialUndress");
            if(whole != 0) wrong.Add("your key while your skin is read again: the whole top");
            kept[who] = Read();
            Frames();
            if((parts, whole) != (1, 0)) wrong.Add($"...and read: {parts} parts, {whole} whole tops");
            ((IList)h.Get("partialSwitches")!).Clear();
            (parts, whole, choices) = (0, 0, new() { ["parts"] = [] });
            Press();
            Frames();
            if((parts, whole) != (1, 0)) wrong.Add($"your key once more, the hand still on the first reading: {parts} parts, {whole} whole tops");
            ((IList)h.Get("partialSwitches")!).Clear();
        } finally {
            Headless.Plugins(null);
            ((GameObject*)who)->DrawObject = null;
            h.Call("ForgetSkins");
            Directory.Delete(root, true);
        }
        check("partial undress asked twice by the same hand, your skin read again between", wrong, "the same part each time, waited for up to three seconds");
    }
}
