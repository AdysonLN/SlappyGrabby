using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy.Tests;

/// <summary>Whose choices go when there are too many auto pairs' of them: never a refusal, and it's said when something allowed goes.</summary>
internal static class PairChoices {
    private const int Most = 500;

    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var said = new List<string>();
        Headless.Answer("IChatGui.Print", args => { said.Add(args[0]!.ToString()!); return null; });
        (string, object?) paused = ("Paused", true), hands = ("HandsOk", true), untouched = ("TouchOk", false), denied = ("AnimSync", Enum.Parse(Headless.SettingsType.GetNestedType("EmotePolicy")!, "Deny"));
        Case("there's room", Most - 1, [paused], gone: -1, told: false);
        Case("the oldest is paused, another has nothing of its own", Most, [paused], gone: 1, told: false, second: []);
        Case("the oldest may hold hands, a later one has nothing of its own", Most, [hands], gone: 7, told: false, seventh: []);
        Case("the oldest is paused, the next may hold hands", Most, [paused], gone: 1, told: true, second: [hands]);
        Case("the oldest isn't to be seen touching you, the next may hold hands", Most, [untouched], gone: 1, told: true, second: [hands]);
        Case("the oldest's animations are refused, the next may hold hands", Most, [denied], gone: 1, told: true, second: [hands]);
        Case("nothing but refusals", Most, [paused], gone: -1, told: false);
        StandIn.Answers.TryRemove("IChatGui.Print", out _);
        check($"over {Most} auto pairs' choices: a refusal is never forgotten", wrong, "so it is");

        // (allowed as an auto pair, added by their code, some of it taken back, taken off the list: what counts from then on)
        wrong.Clear();
        string[] oks = ["HandsOk", "LeashOk", "CarryOk", "KissOk", "UndressOk", "DpsOk", "TouchOk", "ThrowOk", "FluidsOk", "LewdOk"];
        object allow = Enum.Parse(Headless.SettingsType.GetNestedType("EmotePolicy")!, "Allow"), ask = Enum.Parse(allow.GetType(), "Ask");
        foreach(var back in oks.Append("PairEmotes").Append("AnimSync").Append("")) {
            var h = Wire.Start();
            var code = "INVENTED01";
            Headless.Field(Headless.SettingsType, "CodePins")!.SetValue(h.Settings, Activator.CreateInstance(Headless.Field(Headless.SettingsType, "CodePins")!.FieldType));
            ((IDictionary)Headless.Field(Headless.SettingsType, "CodePins")!.GetValue(h.Settings)!).Add("invented", Headless.New("CodePin", ("Uid", code), ("Seen", DateTime.UtcNow)));
            (string, object?)[] given = [.. oks.Select(ok => (ok, (object?)true)), ("PairEmotes", allow), ("AnimSync", allow)];
            var all = (IList)Headless.Field(Headless.SettingsType, "AutoPairPrefs")!.GetValue(h.Settings)!;
            all.Clear();
            all.Add(Headless.New("AutoPairPref", [("Ident", "invented"), ("Uid", code), ("Own", 511), .. given]));
            var pair = Headless.New("SyncPair", ("Uid", code));
            h.Call("TakeAutoChoices", pair);
            foreach(var (name, value) in given) if(!Equals(Of(pair, name), value)) wrong.Add($"{name} didn't go along as they were added");
            if(back.Length > 0) Headless.Set(pair, back, back.EndsWith("Ok") ? false : ask);
            h.Call("LeaveRefusals", pair);
            var left = all.Cast<object>().Single();
            foreach(var (name, value) in given) if(!Equals(Of(left, name), name == back ? Of(pair, name) : value)) wrong.Add($"{(back.Length > 0 ? back : "nothing")} taken back: {name} is {Of(left, name)} after it");
        }
        check("a yes taken back from a pair stays so once they're an auto pair again", wrong, "so it does, and nothing else goes");
        static object? Of(object of, string name) => Headless.Field(of.GetType(), name)!.GetValue(of);

        // (all of them paused, but for those given)
        void Case(string what, int count, (string, object?)[] first, int gone, bool told, (string, object?)[]? second = null, (string, object?)[]? seventh = null) {
            var h = Wire.Start();
            var all = (IList)Headless.Field(Headless.SettingsType, "AutoPairPrefs")!.GetValue(h.Settings)!;
            all.Clear();
            for(var i = 0; i < count; i++)
                all.Add(Headless.New("AutoPairPref", [("Ident", $"invented{i}"), ("Name", $"Invented {i}"), .. i == 0 ? first : i == 1 && second != null ? second : i == 7 && seventh != null ? seventh : [paused]]));
            var were = Idents(all);
            said.Clear();
            h.Call("AutoPrefMake", "somebody new", "Somebody New");
            var now = Idents(all);
            if(now[^1] != "somebody new") wrong.Add($"{what}: the new one isn't there");
            var went = were.Except(now).ToArray();
            if(!went.SequenceEqual(gone < 0 ? [] : [$"invented{gone}"])) wrong.Add($"{what}: gone: {string.Join(", ", went)}");
            if(said.Any(s => s.Contains($"Invented {gone} ")) != told) wrong.Add($"{what}: said: {string.Join(" / ", said)}");
        }
        static string[] Idents(IList all) => all.Cast<object>().Select(p => (string)Headless.Field(p.GetType(), "Ident")!.GetValue(p)!).ToArray();
    }
}