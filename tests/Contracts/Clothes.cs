using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace GrabbySlappy.Tests;

/// <summary>A piece taken off: Glamourer is asked once what's worn, however much is made of the answer.</summary>
internal static class Clothes {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var asked = 0;
        var set = new List<(int Slot, ulong Item)>();
        var body = 1234UL;
        string State() {
            using var packed = new MemoryStream();
            packed.WriteByte(6);
            using(var zip = new GZipStream(packed, CompressionMode.Compress, true)) zip.Write(Encoding.UTF8.GetBytes($"{{\"Equipment\":{{\"Body\":{{\"ItemId\":{body}}}}}}}"));
            return Convert.ToBase64String(packed.ToArray());
        }
        Headless.Plugins(new() {
            ["GetStateBase64"] = _ => { asked++; return (0, (string?)State()); },
            ["SetItem"] = args => { set.Add(((byte)args[1]!, (ulong)args[2]!)); if((byte)args[1]! == 4) body = (ulong)args[2]!; return 0; },
            ["SetBonusItem"] = _ => 0,
        });
        var h = Wire.Start();
        Headless.Around(Headless.Someone("Testa Probe", 0, default));
        Headless.Field(Headless.SettingsType, "UnderwearOn")!.SetValue(h.Settings, true);
        var piece = Headless.New("UndressPiece", [("Item", 77u)]);
        var wear = (System.Collections.IDictionary)Headless.Field(Headless.SettingsType, "UnderwearAs")!.GetValue(h.Settings)!;
        wear.Clear();
        wear[4] = piece;
        var first = body;
        foreach(var (what, item) in new[] { ("the first piece", 77UL), ("the underwear", 0UL) }) {
            (asked, set) = (0, []);
            h.Call("TakeOff", 4, "you");
            if(asked != 1) wrong.Add($"{what}: asked {asked} times");
            if(set.Where(s => s.Slot == 4).Select(s => s.Item).ToArray() is not [var on] || on != item) wrong.Add($"{what}: {string.Join(", ", set)}, not {item} on the body");
            if(h.Get("dressedState") as string is not { } kept) wrong.Add($"{what}: what was worn isn't kept");
            else if(((Dictionary<int, ulong>)h.Call("WornIn", kept)!)[4] != first) wrong.Add($"{what}: something else is kept");
        }
        Headless.Plugins(null);
        check("a piece taken off: what's worn is read once", wrong, "so it is");
    }
}