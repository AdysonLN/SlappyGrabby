using System;
using System.Linq;
using Newtonsoft.Json;

namespace GrabbySlappy.Tests;

// What the Quick Bar keeps, written and read as Dalamud does it (Newtonsoft). No game needed.
internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if(!ok) failed++;
    }

    private static QuickBarSettings Read(string json) => JsonConvert.DeserializeObject<QuickBarSettings>(json)!.Tidy();
    private static QuickBarSettings Again(QuickBarSettings bar) => Read(JsonConvert.SerializeObject(bar));

    private static int Main() {
        var bar = new QuickBarSettings();
        Check("ten slots, the first five filled, off to start with", bar.Slots.Length == 10 && bar.Slots.Take(5).All(s => s != null) && bar.Slots.Skip(5).All(s => s == null) && !bar.On);

        bar.Put(7, "sign:Peace");
        bar.Put(0, null);
        bar.Rows = 2; bar.Vertical = true; bar.X = .25f;
        Check("kept and read back the same, the slots not doubled", Again(bar).Same(bar));
        Check("a slot emptied stays empty", Again(bar).Slots[0] == null);

        bar.Put(3, "newer:thing");
        Check("an action nobody knows stays where it is", Again(bar).Slots[3] == "newer:thing");
        bar.Rows = 1;
        Check("one row: the second one's slots are kept", bar.Shown == 5 && Again(bar).Slots[7] == "sign:Peace");

        var broken = Read("{\"Rows\":99,\"Size\":\"NaN\",\"Fade\":-4,\"X\":7,\"Y\":\"Infinity\",\"Slots\":[\"a:b\",\"  \"]}");
        Check("a broken file: back within what's possible", broken is { Rows: 2, Size: 1f, X: 1f, Y: 0.78f, Fade: QuickBarSettings.FadeLeast } && broken.Slots.Length == 10 && broken.Slots[0] == "a:b" && broken.Slots[1] == null);
        Check("no slots in it at all: the usual ones", Read("{\"Slots\":null}").Slots.SequenceEqual(QuickBarSettings.DefaultSlots()));
        Check("a file from before the bar: as new", Read("{}").Same(new QuickBarSettings()));

        Check("sized with the wheel: on, for a file from before it too", Read("{\"On\":true,\"Size\":1.2}") is { WheelSize: true, Size: 1.2f });
        var noWheel = new QuickBarSettings { WheelSize = false };
        Check("...turned off, it stays off - and counts as a change to save", !Again(noWheel).WheelSize && !noWheel.Copy().WheelSize && !noWheel.Same(new QuickBarSettings()));

        bar = new QuickBarSettings();
        bar.Swap(0, 9);
        Check("dragged onto an empty slot: moved", bar.Slots[0] == null && bar.Slots[9] == "main:kiss");
        bar.Swap(9, 1);
        Check("dragged onto a full one: they change places", bar.Slots[9] == "main:hug" && bar.Slots[1] == "main:kiss");
        var before = bar.Copy();
        bar.Swap(-1, 3); bar.Swap(2, 10); bar.Put(10, "x:y"); bar.Put(-1, "x:y");
        Check("past the ends: nothing happens", bar.Same(before));

        var copy = bar.Copy();
        copy.Put(2, "sign:Wave");
        Check("a copy's slots are its own", bar.Slots[2] == "main:hold");

        foreach(var (rows, vertical) in new[] { (1, false), (2, false), (1, true), (2, true) }) {
            bar.Rows = rows; bar.Vertical = vertical;
            var cells = Enumerable.Range(0, bar.Shown).Select(bar.Cell).ToArray();
            var (across, down) = bar.Grid;
            Check($"{rows} row(s), {(vertical ? "upright" : "lying")}: every slot its own place, none outside", cells.Distinct().Count() == bar.Shown && cells.All(c => c.Column >= 0 && c.Column < across && c.Row >= 0 && c.Row < down));
        }
        Console.WriteLine(failed == 0 ? "all fine" : $"{failed} failed");
        return failed;
    }
}
