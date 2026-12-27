using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Plugin;
using static GrabbySlappy.Tests.Program;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy.Tests;

internal static class Titles {
    internal static void Plain() {
        Check("each count, however typed", StatTitle.Made(" {Count} of {COUNT} ", 17) == ("17 of 17", ""));
        Check("no count in the message", StatTitle.Made("  Ready  ", 0) == ("Ready", ""));
        Check("nothing counted", StatTitle.Made("{count} kills", 0) == ("0 kills", ""));
        Check("nothing typed", StatTitle.Made("   ", 1) == ("", "Type a message."));
        Check("a control in the title", StatTitle.Made("a\nb", 1) == ("", "It has a character Honorific doesn't take."));
        var full = new string('a', 31);
        Check("32 characters once counted", StatTitle.Made(full + "{count}", 9) == (full + "9", ""));
        Check("33 once counted: refused whole", StatTitle.Made(full + "{count}", 10) == ("", "33 characters. Honorific takes up to 32."));

        Vector3 At(int which, float along) => StatTitle.GradientAt(which, along, Vector3.UnitX, Vector3.UnitY);
        Check("two colours, back to the first", At(-1, 0) == Vector3.UnitX && At(-1, .5f) == Vector3.UnitY &&
            At(-1, .75f) == new Vector3(.5f, .5f, 0) && At(-1, 1) == Vector3.UnitX);
        Check("a preset, before and after a turn", At(4, -.25f) == new Vector3(.5f) && At(4, 1.5f) == Vector3.Zero);
        Check("the first rainbow colour", At(0, 0) == new Vector3(229 / 255f, 0, 0));

        var turns = new TitleTurns();
        bool[] ready = [true, false, true];
        int Always(long at) => turns.Always(ready, 2, at, 10000);
        Check("the last shown first, ten seconds each", Always(100) == 2 && Always(10099) == 2 && Always(10100) == 0);
        Check("one turned off is skipped", Always(20100) == 2);
        ready[2] = false;
        Check("the current one turned off: on to the next at once", Always(20101) == 0);
        ready[0] = false;
        Check("none to show", Always(20102) == -1);

        turns.Forget();
        ready = [true, true, true];
        int[] counts = [2, 0, 1];
        int Risen(long at) => turns.Risen(counts, ready, at, 1000);
        Check("counts already there don't start a turn", Risen(30000) == -1);
        counts[0]++;
        Check("one went up", Risen(30100) == 0);
        counts[0]++;
        Check("up again: a second from then", Risen(30900) == 0 && Risen(31899) == 0 && Risen(31900) == -1);
        counts[0]++; counts[1]++; counts[2]++;
        Check("several at once: the least recently shown first", Risen(32000) == 1 && Risen(32999) == 1 &&
            Risen(33000) == 2 && Risen(34000) == 0 && Risen(35000) == -1);
        turns.Show(2, 35100);
        Check("picked in the editor", Risen(35100) == 2);
        turns.Forget();
        counts[1]++;
        Check("off and back on: nothing carried over", Risen(35200) == -1);
    }

    // The title Honorific has for the local player. Only its four gates answer.
    internal static unsafe void Honorific() {
        var me = Headless.Someone("Probe", 0, Vector3.Zero);
        Headless.Around(me);
        var running = false;
        var plugin = StandIn.Make<IExposedPlugin>(new Dictionary<string, StandIn.Answer> {
            ["InternalName"] = (_, _) => "Honorific", ["IsLoaded"] = (_, _) => running, ["Version"] = (_, _) => new Version(1, 0),
        });
        Headless.Answer("IDalamudPluginInterface.InstalledPlugins", _ => new[] { plugin });
        Action? ready = null;
        const string own = """{"Title":"Before","IsPrefix":false}""";
        var shown = "";
        string Current() => shown.Length > 0 ? shown : own;
        var sets = 0;
        var refuse = false;
        var refused = 0;
        var refuseClear = false;
        var clears = 0;
        StandIn.Answers["IDalamudPluginInterface.GetIpcSubscriber"] = (method, args) => {
            var name = (string)args[0]!;
            if(!name.StartsWith("Honorific.")) return StandIn.Make(method.ReturnType);
            return StandIn.Make(method.ReturnType, new Dictionary<string, StandIn.Answer> {
                ["Subscribe"] = (_, a) => { if(name == "Honorific.Ready") ready += (Action)a[0]!; return null; },
                ["Unsubscribe"] = (_, a) => { if(name == "Honorific.Ready") ready -= (Action)a[0]!; return null; },
                ["InvokeFunc"] = (_, a) => name == "Honorific.GetCharacterTitle" && a[0] is 0 ? Current() : "",
                ["InvokeAction"] = (_, a) => {
                    if(a[0] is 0 && name == "Honorific.SetCharacterTitle") {
                        if(refuse) { refused++; throw new InvalidOperationException("title refused"); }
                        shown = (string)a[1]!;
                        sets++;
                    }
                    if(a[0] is 0 && name == "Honorific.ClearCharacterTitle") {
                        clears++;
                        if(refuseClear) throw new InvalidOperationException("title kept");
                        shown = "";
                    }
                    return null;
                },
            });
        };
        var h = Headless.Start();
        var titles = h.Get("honorificTitle")!;
        void Tick() {
            // Let both the plugin list and the counts be looked at again without waiting a second.
            Headless.Set(h.Get("pluginLinks")!, "pluginsAskedAt", -1000L);
            Headless.Set(titles, "titleLookedAt", -1000L);
            titles.GetType().GetMethod("UpdateHonorificTitle", Headless.Any)!.Invoke(titles, null);
        }
        string Text() {
            using var data = JsonDocument.Parse(Current());
            return data.RootElement.GetProperty("Title").GetString()!;
        }
        var stats = (IDictionary)Headless.Field(Headless.SettingsType, "HonorificStats")!.GetValue(h.Settings)!;
        h["Enabled"] = h["HonorificOn"] = h["HonorificAlways"] = true;
        stats["Kills"] = Headless.New("HonorificStat", ("On", true));
        Tick();
        Check("Honorific isn't running: listening once, nothing sent", sets == 0 && ready?.GetInvocationList().Length == 1);
        var store = h.Get("store")!;
        store.GetType().GetMethod("Flush", Headless.Any)!.Invoke(store, null);
        running = true;
        ready?.Invoke();
        Tick();
        Check("Honorific started late: the title sent once", sets == 1 && Text() == "0 kills", shown);
        Check("remembering which was shown doesn't ask for a save", Headless.Field(Headless.SettingsType, "HonorificLast")!.GetValue(h.Settings) is "Kills" &&
            Headless.Field(store.GetType(), "touched")!.GetValue(store) is false);
        Tick();
        Check("unchanged: left alone", sets == 1);
        shown = "";
        ready?.Invoke();
        Check("Honorific ready again: nothing sent till the frame", sets == 1 && shown == "", shown);
        Tick();
        Check("Honorific started again: given the same title again", sets == 2 && Text() == "0 kills", shown);
        Tick();
        Check("the next frame: the same start isn't acted on twice", sets == 2, sets);
        running = false;
        shown = "";
        Tick();
        Check("Honorific gone: no more titles", sets == 2);
        running = true;

        stats["SlapsGiven"] = Headless.New("HonorificStat", ("On", true));
        stats["SlapsTaken"] = Headless.New("HonorificStat", ("On", true), ("Text", "Taken {count}"));
        titles.GetType().GetMethod("TitlePicked", Headless.Any)!.Invoke(titles, [0]);
        Tick();
        Check("a stat turned on: its turn at once", Text() == "0 slaps given", shown);
        titles.GetType().GetMethod("TitleTyped", Headless.Any)!.Invoke(titles, [1]);
        Tick();
        Check("still typing: the new message waits", Text() == "0 slaps given", shown);
        Headless.Set(titles, "titleTypedAt", 0L);
        Tick();
        Check("done typing: the edited stat's turn", Text() == "Taken 0", shown);

        (string Key, string Title)[] all = [
            ("SlapsGiven", "7 slaps given"), ("SlapsTaken", "Slapped 7 times"), ("HandsHeld", "Held hands 7 times"),
            ("LeashesClipped", "7 leashes clipped on"), ("TimesLeashed", "Leashed 7 times"), ("KissesGiven", "7 kisses given"),
            ("KissesTaken", "Kissed 7 times"), ("HugsGiven", "7 hugs given"), ("HugsTaken", "Hugged 7 times"),
            ("Kills", "7 kills"), ("Deaths", "7 deaths"), ("ImpactsGiven", "7 impacts given"), ("ImpactsTaken", "7 impacts taken"),
            ("SucksGiven", "7 sucks given"), ("SucksTaken", "7 sucks taken"), ("StrokesGiven", "7 strokes given"),
            ("StrokesTaken", "7 strokes received"), ("Undressed", "Undressed 7 times"), ("Filled", "Filled 7 times"),
            ("Came", "Came 7 times"), ("Climaxes", "Climaxed 7 times"),
        ];
        foreach(var (key, title) in all) {
            stats.Clear();
            stats[key] = Headless.New("HonorificStat", ("On", true));
            h["Stat" + key] = 7;
            Tick();
            Check($"the title for {key}", Text() == title, shown);
            h["Stat" + key] = 0;
        }
        var you = (Character*)me.Address;
        you->DrawData.CustomizeData.Race = 3;
        Tick();
        Check("a Lalafell: the 18+ title taken off", shown == "", shown);
        you->DrawData.CustomizeData.Race = 0;
        stats.Clear();
        stats["Kills"] = Headless.New("HonorificStat", ("On", true), ("Text", "Score {count}"));
        Tick();
        Check("your own message", Text() == "Score 0", shown);
        shown = "{\"Title\":\"Another\"}";
        h["HonorificOn"] = false;
        Tick();
        Check("switched off: somebody else's title stays", Text() == "Another", shown);
        shown = "";
        h["HonorificOn"] = true;
        Tick();
        Check("on again: shown again", Text() == "Score 0", shown);

        // End the wait without sleeping. The title clock counts milliseconds, Retry counts seconds.
        void RestOver(int seconds) {
            var retry = Headless.Field(titles.GetType(), "titleRetry")!.GetValue(titles)!;
            var till = (double)Headless.Field(retry.GetType(), "till")!.GetValue(retry)!;
            var at = (long)Headless.Field(titles.GetType(), "titleLookedAt")!.GetValue(titles)! / 1000d;
            Check($"a refused title waits {seconds} seconds", till == at + seconds, till - at);
            Tick();   // (still resting)
            Headless.Set(retry, "till", at);
        }
        var warnings = 0;
        Headless.Answer("IPluginLog.Warning", args => { if(args[0] is string line && line.StartsWith("[title]")) warnings++; return null; });
        h["LoggingOn|loggingOn"] = true;
        refuse = true;
        Headless.Set(stats["Kills"]!, "Text", "Kills {count}");
        Tick();
        RestOver(5);
        Tick();
        RestOver(10);
        Check("two refusals: said once, no more attempts while resting", refused == 2 && warnings == 1 && Text() == "Score 0", $"{refused}, {warnings}, {shown}");
        refuse = false;
        h["StatKills"] = 8;
        Tick();
        Check("without a restart: the count as it is now", Text() == "Kills 8", shown);
        refuse = true;
        Headless.Set(stats["Kills"]!, "Text", "Score {count}");
        Tick();
        Check("a new failure after success is said again", refused == 3 && warnings == 2, warnings);
        refuse = false;
        shown = "";
        ready?.Invoke();
        Tick();
        Check("Honorific started anew: no wait left", Text() == "Score 8", shown);

        void On(bool on) { h["HonorificOn"] = on; Tick(); }
        void Logout() => titles.GetType().GetMethod("Stop", Headless.Any)!.Invoke(titles,
            [Enum.Parse(Headless.Dll.GetType("GrabbySlappy.LeftWhy", true)!, "LoggedOut")]);
        void TryAgain() => Headless.Set(Headless.Field(titles.GetType(), "takeOffRetry")!.GetValue(titles)!, "till", 0d);

        shown = """{"Title":"Score 8","IsPrefix":false}""";
        On(false);
        Check("same words below the name: left alone", Text() == "Score 8", shown);
        On(true);
        shown = """{"Title":"Score 8","IsPrefix":true,"IsOriginal":true}""";
        Logout();
        Check("the game's own with the same words: left alone", Text() == "Score 8", shown);
        h["HonorificColourOn"] = true;
        h["HonorificColour"] = Vector3.UnitX;
        Tick();
        shown = """{"Title":"Score 8","IsPrefix":true,"Color":{"X":0,"Y":1,"Z":0}}""";
        On(false);
        Check("same words in another colour: left alone", Text() == "Score 8", shown);
        On(true);
        shown = """{"IsOriginal":false,"Color":{"X":1.0,"Y":0.0,"Z":0.0},"IsPrefix":true,"Title":"Score 8"}""";
        var sent = sets;
        On(false);
        Check("our colour as Honorific writes it: your title back without pinning it", Current() == own && sets == sent, shown);

        On(true);
        refuseClear = true;
        var before = clears;
        On(false);
        Tick();
        TryAgain();
        Tick();
        Check("taking it off failed twice: a pause and one warning", clears == before + 2 && warnings == 3 && Text() == "Score 8", warnings);
        refuseClear = false;
        shown = """{"Title":"Score 8","IsPrefix":true}""";
        TryAgain();
        Tick();
        Check("changed during the pause: checked again and left alone", clears == before + 2 && Text() == "Score 8", shown);
        On(true);
        refuseClear = true;
        On(false);
        refuseClear = false;
        TryAgain();
        Tick();
        Check("still turned off: your title back after the pause", Current() == own, shown);

        On(true);
        refuseClear = true;
        On(false);
        refuseClear = false;
        Logout();
        Check("logged out while resting: your title back", Current() == own, shown);
        On(true);
        before = clears;
        refuseClear = true;
        Logout();
        refuseClear = false;
        On(false);
        Check("a failed last attempt doesn't follow the next character", clears == before + 1 && Text() == "Score 8" &&
            Headless.Field(titles.GetType(), "takeOffRetry")!.GetValue(titles) == null, shown);
        On(true);
        refuseClear = true;
        On(false);
        refuseClear = false;
        h["LoggingOn|loggingOn"] = false;
        h.Call("Dispose");
        Check("unloaded while resting: your title back and listener gone", Current() == own && ready == null, shown);
    }
}
