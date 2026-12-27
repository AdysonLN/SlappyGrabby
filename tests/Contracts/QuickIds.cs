using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GrabbySlappy.Tests;

/// <summary>What can go on the Quick Bar: quickbar.txt, in the picker's order. A slot is saved by its id, so one that's gone or called otherwise is an empty
/// question mark on somebody's bar. One that's new goes into the list too.</summary>
internal static class QuickIds {
    public static void Run(string here, Action<string, IReadOnlyList<string>, string> check) {
        var h = Headless.Start();
        h.Setting("DpsOn", true);
        var favorites = (IList)Activator.CreateInstance(Headless.SettingsType.GetField("IdleFaceFavorites", Headless.Any)!.FieldType)!;
        favorites.Add(Headless.New("IdleFacePreset", ("Name", "Smug")));
        h.Setting("IdleFaceFavorites", favorites);

        var sources = ((IEnumerable)h.Get("quickBar.catalog.Sources")!).Cast<object>().ToArray();
        var now = new List<string>();
        var lost = new List<string>();
        foreach(var source in sources)
            foreach(var action in ((IEnumerable)((Delegate)Of(source, "Actions")).DynamicInvoke()!).Cast<object>()) {
                var (id, label) = ((string)Of(action, "Id"), (string)Of(action, "Label"));
                now.Add($"{Of(source, "Name")} | {id} | {label}");
                var finds = sources.Select(s => (Source: s, Action: ((Delegate)Of(s, "Find")).DynamicInvoke(id))).Where(f => f.Action != null).ToArray();
                if(finds.Length != 1 || finds[0].Source != source || (string)Of(finds[0].Action!, "Label") != label) lost.Add($"{id}: {finds.Length} groups know it");
            }
        var before = File.ReadAllLines(Path.Combine(here, "quickbar.txt")).Where(l => l.Length > 0 && l[0] != '#').ToArray();
        check("what can go on the Quick Bar", before.Except(now).Select(l => "gone: " + l).Concat(now.Except(before).Select(l => "new: " + l)).ToArray(), $"{now.Count} actions");
        check("...in the same order", before.SequenceEqual(now) ? [] : ["not in quickbar.txt's order"], "so it is");
        check("...each found by its id, by its own group", lost, "so they are");

        // (one that isn't there: nobody's, or everybody would take another's for theirs)
        var taken = new[] { "main:gone", "main:tail", "prop:rp_gone", "sign:Gone", "sign:1", "face:0", "facefav:Gone", "dps:top:99", "hold", "" }
            .Where(id => sources.Any(s => ((Delegate)Of(s, "Find")).DynamicInvoke(id) != null)).ToArray();
        check("...and one that isn't there by nobody", taken, "so it is");
        h.Setting("DpsOn", false);
        check("...with DPS switched off none of its own", ((IEnumerable)((Delegate)Of(sources[^1], "Actions")).DynamicInvoke()!).Cast<object>().Select(a => (string)Of(a, "Id")).ToArray(), "so there are none");
        var slots = (string?[])h.Get("quickBar.config.QuickBar.Slots")!;
        check("...and all of it that a bar comes with", slots.Where(s => s != null && !now.Any(l => l.Contains($" | {s} | "))).ToArray()!, "is there");
    }

    private static object Of(object one, string what) => one.GetType().GetProperty(what, Headless.Any)!.GetValue(one)!;
}
