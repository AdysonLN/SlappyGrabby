using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy.Tests;

// What Right Now says about a partner animation (AnimStatus, source/AnimStatus.cs), from packets as Plappy writes them
// (Plappy/Sync/PairPacket.cs). No game needed.
internal static class Program {
    private static int failed;

    private static void Check(string what, string saw, string want) {
        var ok = saw == want;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {saw}{(ok ? "" : $"   (wanted: {want})")}");
        if(!ok) failed++;
    }

    private static string Host(long start, int people = 2) =>
        $$"""{"v":2,"k":"h","s":"0a1b2c3d","n":"Hug","m":"Mod","t":{{start}},"r":[{{string.Join(",", Enumerable.Range(0, people).Select(i => $"[\"UID{i}\",\"Top\",\"emote/hug\",\"{new string('A', 40)}\",1234,\"\",0,0,0,0,0]"))}}]}""";

    private static string Join(int step, string why = "") => $$"""{"v":2,"k":"j","s":"0a1b2c3d","st":{{step}},"w":"{{why}}"}""";

    private static AnimPerson Person(string name, bool yes, string? says = null, bool? has = true) => new(name, yes, says == null ? null : AnimStatus.Read(says), has);

    private static string Rows(string? title, string? mine, bool held, params AnimPerson[] people) =>
        string.Join(" / ", AnimStatus.Rows(title, mine == null ? null : AnimStatus.Read(mine), people, held).Select(r => $"[{r.Mark}] {(r.What.Length > 0 ? r.What + ": " : "")}{r.Rest}"));

    private static int Main() {
        Check("nothing", Rows(null, null, false), "");
        Check("alone", Rows(null, null, true), "[Playing] Animation: playing");

        Check("asked", Rows("Hug", Host(0), false, Person("Ann", false)), "[Asked] You asked: \"Hug\": Ann hasn't answered yet");
        Check("asked, no Plappy", Rows("Hug", Host(0), false, Person("Ann", false, has: false)), "[Asked] You asked: \"Hug\": Ann can't answer: Plappy hasn't been seen on their side");
        Check("yes, no word yet", Rows("Hug", Host(0), true, Person("Ann", true)), "[Working] Animation: \"Hug\": Ann said yes, getting ready");
        Check("they look", Rows("Hug", Host(0), true, Person("Ann", true, Join(0))), "[Working] Animation: \"Hug\": Ann said yes, looking for it in their mods");
        Check("they lack it", Rows("Hug", Host(0), true, Person("Ann", true, Join(1))), "[Working] Animation: \"Hug\": Ann said yes, waiting for the file from you");
        Check("they get ready", Rows("Hug", Host(0), true, Person("Ann", true, Join(2))), "[Working] Animation: \"Hug\": Ann said yes, getting ready");
        Check("they're ready", Rows("Hug", Host(0), true, Person("Ann", true, Join(3))), "[Working] Animation: \"Hug\": Ann is ready, getting you into place");
        Check("plays", Rows("Hug", Host(5), true, Person("Ann", true, Join(3))), "[Playing] Animation: \"Hug\": playing with Ann");
        Check("two asked", Rows("Hug", Host(0, 3), false, Person("Ann", true, Join(3)), Person("Bo", false)),
            "[Asked] You asked: \"Hug\": 1 of 2 said yes / [Ready] Ann is ready / [Asked] Bo hasn't answered yet");
        Check("two said yes", Rows("Hug", Host(0, 3), true, Person("Ann", true, Join(3)), Person("Bo", true, Join(1))),
            "[Working] Animation: \"Hug\": 1 of 2 ready / [Ready] Ann is ready / [Working] Bo said yes, waiting for the file from you");
        Check("two play", Rows("Hug", Host(5, 3), true, Person("Ann", true, Join(3)), Person("Bo", true, Join(3))), "[Playing] Animation: \"Hug\": playing with Ann and Bo");

        Check("you look", Rows("Hug", Join(0), true, Person("Ann", true, Host(0))), "[Working] Animation: \"Hug\": looking for it in your mods");
        Check("you lack it", Rows("Hug", Join(1), true, Person("Ann", true, Host(0))), "[Working] Animation: \"Hug\": not in your mods, waiting for Ann to send it");
        Check("you get ready", Rows("Hug", Join(2), true, Person("Ann", true, Host(0))), "[Working] Animation: \"Hug\": getting you into place");
        Check("you're ready", Rows("Hug", Join(3), true, Person("Ann", true, Host(0))), "[Ready] Animation: \"Hug\": you're ready, waiting for Ann to start it");
        Check("you play", Rows("Hug", Join(3), true, Person("Ann", true, Host(5))), "[Playing] Animation: \"Hug\": playing with Ann");
        Check("three play", Rows("Hug", Join(3), true, Person("Ann", true, Host(5, 4))), "[Playing] Animation: \"Hug\": playing with Ann and 2 more");
        Check("you couldn't", Rows("Hug", Join(4, "Your partner is busy."), false, Person("Ann", true, Host(0))), "[Over] Animation: \"Hug\" didn't start");

        string Ends(string uid, string[]? to, string? mine) => AnimStatus.Ends(uid, to, mine == null ? null : AnimStatus.Read(mine)) ? "asks" : "no";
        Check("theirs, nothing on", Ends("C", null, null), "no");
        Check("theirs, you play someone's", Ends("C", ["A"], Join(3)), "asks");
        Check("theirs, you play yours", Ends("C", ["A", "B"], Host(5, 3)), "asks");
        Check("theirs, you've asked others", Ends("C", ["A"], Host(0)), "asks");
        Check("theirs, you've asked them", Ends("C", ["C"], Host(0)), "no");
        Check("theirs, yours didn't start", Ends("C", ["A"], Join(4)), "no");
        Check("theirs, in one this doesn't know", Ends("C", ["A"], "{\"v\":3}"), "asks");

        // (a Plappy whose packets this doesn't know)
        Check("unknown, asked", Rows("Hug", "{\"v\":3}", false, Person("Ann", false)), "[Asked] You asked: \"Hug\": Ann hasn't answered yet");
        Check("unknown, on", Rows("Hug", "{\"v\":3}", true, Person("Ann", true, "{\"v\":3}")), "[Playing] Animation: \"Hug\": on with Ann");
        foreach(var bad in new[] { "", "x", "[]", "{}", "{\"v\":\"2\"}", "{\"v\":2,\"k\":\"h\"}", "{\"v\":2,\"k\":\"h\",\"t\":1.5,\"r\":[]}", "{\"v\":2,\"k\":\"h\",\"t\":1,\"r\":3}", Join(9), "{\"v\":2,\"k\":\"j\",\"st\":1,\"w\":4}" })
            Check($"not read: {bad}", AnimStatus.Read(bad)?.ToString() ?? "null", "null");
        Check("why, cleaned", AnimStatus.Read(Join(4, "Busy.\\n" + new string('x', 200)))!.Why, "Busy." + new string('x', 95));

        Check("idle", AnimStatus.Idle(true, ["Ann", "Bo", "Cy", "Di"]), "none (you can invite Ann, Bo and 2 more)");
        Check("idle, nobody", AnimStatus.Idle(true, []), "none (nobody near you to invite)");
        Check("idle, not connected", AnimStatus.Idle(false, []), "none (sync isn't connected, so only alone)");
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
