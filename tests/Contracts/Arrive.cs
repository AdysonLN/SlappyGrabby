using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy.Tests;

/// <summary>That what's allowed, refused and let go of gets there: for another code, with too much to say at once, with a part nobody
/// can read, and from another plugin on another thread.</summary>
internal static class Arrive {
    private const string Older = "TESTAOLD55";

    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        PairAccess(check);
        Codes(check);
        Full(check);
        Fuller(check);
        Noes(check);
        AnimBack(check);
        Heard(check);
        PropsByNumber(check);
        HandedOver(check);
        Back(check);
        PosedHands(check);
        Ipc(check);
        Queues(check);
        KeptPages(check);
        HoldPicks(check);
        BusyHand(check);
        Swaps(check);
        SwapWithYou(check);
    }

    private static void Is(List<string> wrong, string what, object? now, object? wanted) { if(!Equals(now, wanted)) wrong.Add($"{what}: {Show.Value(now)}, not {Show.Value(wanted)}"); }
    private static object? Of(object? it, string field) => Headless.PairValue(it!, field);

    private static void PairAccess(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        const string uid = Wire.PalUid;
        var remotes = (IDictionary)h.Get("remotes")!;
        var actor = (nint)Of(remotes[uid], "Owner")!;
        h.Call("RefreshIdents");
        var ident = ((Dictionary<string, nint>)h.Get("byIdent")!).Single(p => p.Value == actor).Key;
        void Take(string text) => h.Call("TakeSync", text);
        void Here() => Take($$"""{"t":"here","from":"{{uid}}","ident":"{{ident}}","zone":"0:0"}""");
        void State() => Take($$$"""{"t":"state","from":"{{{uid}}}","d":{"v":1,"h":[]}}""");
        void Retry() {
            h["autoWaitTriedAt"] = DateTime.MinValue;
            h.Call("RetryAutoHeld");
        }
        void Bound(string what, nint? expected) =>
            Is(wrong, what, remotes[uid] is { } remote ? Of(remote, "BoundActor") : null, expected);

        h["sync"] = Headless.New("SyncClient");
        Take("""{"t":"welcome","uid":"TESTASELF4"}""");
        Take($$"""{"t":"autopairs","uids":["{{uid}}"]}""");
        Here();
        State();
        Bound("only the server knows them", null);
        h.Put("autoHandledFound", actor);
        h.Call("UpdateAutoPairs");
        Retry();
        Bound("the sync plugin caught up", actor);
        h.Call("ForgetSyncPlugins");
        State();
        Bound("still nearby, no longer synced", null);
        h.Put("autoHandledFound", actor);
        Take($$$"""{"t":"state","from":"{{{uid}}}","d":{"v":1,"h":[],"nh":1}}""");
        Bound("synced again", actor);
        Retry();
        Is(wrong, "a newer state arrived before the retry", remotes[uid] is { } back ? Of(back, "HairOff") : null, true);
        void Listed(bool on) {
            (h["listed"], h["autoAskedAt"]) = ((Func<nint, bool>)(who => on && who == actor), DateTime.MinValue);
            h.Call("UpdateAutoPairs");
            State();
        }
        Listed(true);
        Bound("on your blacklist or mute list", null);
        Listed(false);
        Bound("off it again", actor);
        Take("""{"t":"autopairs","uids":[]}""");
        Bound("off the server's list", null);
        Here();
        State();
        Bound("only the sync plugin knows them", null);

        // (gone while both their character and their state were waiting)
        h.Call("ForgetSyncPlugins");
        Take($$"""{"t":"autopairs","uids":["{{uid}}"]}""");
        Here();
        State();
        Take($$"""{"t":"gone","from":"{{uid}}"}""");
        Take($$"""{"t":"autopairs","uids":["{{uid}}"]}""");
        h.Put("autoHandledFound", actor);
        Retry();
        Bound("back on the list without a new presence", null);

        var pair = Headless.New("SyncPair", ("Uid", uid));
        h["SyncPairs"] = new[] { pair };
        Take("""{"t":"welcome","uid":"TESTASELF4"}""");
        h.Put("byIdent");
        Here();
        State();
        Bound("direct pair out of sight", null);
        h.Call("RefreshIdents");
        h.Call("RetryDirectHeld");
        Bound("direct pair back in sight", actor);
        h.Call("SetDirectPaused", pair, true);
        h.Put("autoHandledFound", actor);
        h.Call("UpdateAutoPairs");
        Take($$"""{"t":"autopairs","uids":["{{uid}}"]}""");
        Here();
        State();
        Bound("paused direct pair on the auto list", null);
        check("a pair's state needs their character and permission to send", wrong, "only while both are there");
    }

    // ---- permissions for another code

    private static void Codes(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        foreach(var (said, other) in new (string?, string?)[] { ("Allow", null), ("Deny", "Deny"), ("Ask", "Ask"), (null, null) })
            foreach(var field in new[] { "AnimSync", "PairEmotes" }) {
                object pref = Pref(said, field);
                Is(wrong, $"{field} {said ?? "unset"}, the same code", Of(h.Call("AutoPrefAs", pref, Older), field)?.ToString(), said);
                Is(wrong, $"{field} {said ?? "unset"}, another code", Of(h.Call("AutoPrefAs", pref, Wire.PalUid), field)?.ToString(), other);
                Is(wrong, $"{field} {said ?? "unset"}, as it's kept", Of(pref, field)?.ToString(), said);
            }
        check("Animation Sync for another code: allowed falls away, denied stays", wrong, "so it is");

        wrong = new();
        h.Put("syncPeers", Wire.PalUid, Headless.New("PeerInfo", ("Ident", "invented"), ("Online", true)));
        var saved = Headless.New("AutoPairPref", ("Ident", "invented"), ("Uid", Older), ("Own", 511), ("TouchOk", false), ("ThrowOk", false), ("FluidsOk", true), ("CarryOk", true), ("LewdOk", true));
        h["AutoPairPrefs"] = new[] { saved };
        var target = Headless.New("PairTarget", ("Ident", "invented"), ("Uid", Wire.PalUid), ("Name", "invented"));
        var draft = h.Call("ReadTargetChoices", target, null, saved)!;
        Is(wrong, "18+ shown for the new code", Of(draft, "Lewd"), false);
        Is(wrong, "opening leaves the old code's choice alone", Of(saved, "LewdOk"), true);
        Headless.Set(draft, "Hands", true);
        h.Call("ApplyChoices", target, null, draft);
        Is(wrong, "saved for", Of(saved, "Uid"), Wire.PalUid);
        Is(wrong, "hands allowed", Of(saved, "HandsOk"), true);
        Is(wrong, "touch still refused", Of(saved, "TouchOk"), false);
        Is(wrong, "throws still refused", Of(saved, "ThrowOk"), false);
        Is(wrong, "carry left behind", Of(saved, "CarryOk"), false);
        Is(wrong, "18+ left behind", Of(saved, "LewdOk"), false);
        check("editing an auto pair's permissions after a code change", wrong, "only the new grant and the earlier refusal");
    }
    private static object Pref(string? said, string field) =>
        Headless.New("AutoPairPref", ("Ident", "invented"), ("Uid", Older), (field, said == null ? null : Enum.Parse(Headless.SettingsType.GetNestedType("EmotePolicy")!, said)));

    // ---- too much at once

    private const int Most = 7900 - 60;

    /// <summary>What's sent with an animation's text that long beside all that must arrive.</summary>
    private static (string State, int Bytes, Headless By) Sent(int length, string of = "x") {
        var h = Wire.Start();
        var later = DateTime.UtcNow.AddHours(1);
        foreach(var denied in new[] { "handsDenied", "leashDenied" }) h.Put(denied, Wire.OtherUid, later);
        (h["undressCount"], h["undressTo"], h["undressSlot"]) = (2, "invented", 4);
        (h["letGoCount|letGo.Count"], h["claimCount|leading.claimCount"], h["climaxSyncCount"], h["cleanSyncCount"], h["HairOff"]) = (9, 4, 3, 2, true);
        Wire.Wave(h);
        Wire.Ready(h);
        Wire.Props(h, (0, "rp_wine"));
        (h["animPluginAt|animationSync.animPluginAt"], h["animMine|animationSync.animMine"]) = (Environment.TickCount64, Headless.New("AnimTold", ("To", new[] { Wire.PalUid })));
        h["animMineText|animationSync.animMineText"] = $"[[\"{Wire.PalUid}\"],77,\"Invented\",\"{string.Concat(Enumerable.Repeat(of, length))}\"]";
        h.Put("animNo|animationSync.animNo", new object[] { Wire.OtherUid, 78 }, 1L);
        var text = Wire.Sent(h);
        return (text, Encoding.UTF8.GetByteCount(text), h);
    }
    private static HashSet<string> Words(string message) {
        using var d = JsonDocument.Parse(message);
        return d.RootElement.GetProperty("d").EnumerateObject().Select(w => w.Name).ToHashSet();
    }
    private static readonly string[] Look = ["jgr", "pl", "tp", "cs", "csp"], Moves = ["jg", "jgd", "jgs", "mo", "ho", "hg", "bf", "tj"];

    private static void Full(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var all = Words(Sent(0).State);
        foreach(var word in new[] { "h", "hn", "ln", "lg", "lc", "nh", "ses", "cx", "cc", "anim", "animNo", "rpp" }.Concat(Look).Concat(Moves)) if(!all.Contains(word)) wrong.Add($"\"{word}\" isn't said to begin with");
        // (as long as it is with nothing in the animation: the rest is how much fits)
        var h = Sent(0).By;
        var plain = Encoding.UTF8.GetByteCount(((StringBuilder)h.Call("stateOut.Write", 0)!).ToString());
        int Without(int what) => plain - Encoding.UTF8.GetByteCount(((StringBuilder)h.Call("stateOut.Write", what)!).ToString());
        int props = Without(1), looks = Without(2), moves = Without(3);
        if(!(0 < props && props < looks && looks < moves)) wrong.Add($"left out {props}, {looks}, {moves} bytes");
        foreach(var (what, length, gone) in new (string, int, string[])[] {
            ("just under", Most - plain, []), ("just over", Most - plain + 1, ["rpp"]), ("just under without your props", Most - plain + props, ["rpp"]),
            ("just over that", Most - plain + props + 1, ["rpp", .. Look]),
            ("just under without how you look", Most - plain + looks, ["rpp", .. Look]), ("just over that too", Most - plain + looks + 1, ["rpp", .. Look, .. Moves]),
            ("just under without all of it", Most - plain + moves, ["rpp", .. Look, .. Moves]) }) {
            var (state, bytes, _) = Sent(length);
            if(state.Length == 0) { wrong.Add($"{what}: nothing sent"); continue; }
            var left = Words(state);
            Is(wrong, what + ": left out", string.Join(' ', all.Except(left).Order()), string.Join(' ', gone.Order()));
            Is(wrong, what + ": said instead", string.Join(' ', left.Except(all)), gone.Length > 0 ? "rpk" : "");
            if(bytes > 7950) wrong.Add($"{what}: {bytes} bytes");
        }
        // (one that fits is what it was before anything could be left out: word for word what's put together, the moment of sending beside it)
        var (fits, _, by) = Sent(Most - plain);
        Is(wrong, "one that fits, to the byte", Regex.Replace(fits, ",\"(duoSent|animSent)\":[\\d.]+", ""), "{\"t\":\"state\",\"d\":" + by.Call("stateOut.Write", 0) + "}");
        // (more than even that: the animation goes too, the rest is there - and it's said, once)
        var said = new List<string>();
        var (least, bytesLeft, too) = Sent(9000);
        string[] without = ["rpp", .. Look, .. Moves, "anim"];
        if(least.Length == 0) wrong.Add("far too much: nothing sent");
        else Is(wrong, "far too much: left out", string.Join(' ', all.Except(Words(least)).Order()), string.Join(' ', without.Order()));
        if(bytesLeft > 7950) wrong.Add($"far too much: {bytesLeft} bytes");
        Headless.Answer("IPluginLog.Warning", args => { said.Add(string.Join(" | ", args.OfType<string>())); return null; });
        too["LoggingOn|loggingOn"] = true;
        var writes = too.Its("stateOut");
        Headless.Set(writes, "leftOutSaid", 0);
        for(var i = 0; i < 3; i++) {
            Headless.Set(writes, "sentAt", DateTime.MinValue);
            Headless.Set(writes, "lookedAt", 0L);
            // (nothing new: not sent again)
            Is(wrong, "far too much, again", Wire.Sent(too), "");
        }
        too["LoggingOn|loggingOn"] = false;
        Is(wrong, "times it's said", said.Count(l => l.Contains("too much at once") && l.Contains("the longest of the rest: anim,")), 1);
        check("too much at once: looks left out in their order, never a refusal, a release, a hand or a count", wrong, $"{plain} bytes to begin with, {props}, {looks} and {moves} of them can go");

        wrong = new();
        // (three bytes each: by its characters it would fit with room to spare)
        var (wide, much, _) = Sent((Most - plain) / 3 + 40, "\u624b");
        if(wide.Length is 0 or > Most - 500) wrong.Add($"{wide.Length} characters");
        if(much > 7950) wrong.Add($"{much} bytes sent");
        if(wide.Length > 0 && Words(wide).Contains("rpp")) wrong.Add("nothing left out");
        // (and across the pieces it's put together in)
        var text = new StringBuilder(16);
        for(var i = 0; i < 500; i++) text.Append("a\u00e9\u624b");
        Is(wrong, "its bytes", h.Call("stateOut.Bytes", text), 3000);
        check("how long it is is counted in bytes", wrong, $"{wide.Length} characters, {much} bytes");
    }

    /// <summary>Too long with all that left out: what's refused, let go of and counted still goes, whatever it takes.</summary>
    private static void Fuller(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var trim = Headless.Dll.GetType("GrabbySlappy.StateTrim")!;
        (string Text, List<string> Gone) Fit(string state, int most) {
            var gone = new List<string>();
            var text = (string)trim.GetMethod("Fit", Headless.Any)!.Invoke(null, [state, most, gone])!;
            if(Encoding.UTF8.GetByteCount(text) > most) wrong.Add($"{Encoding.UTF8.GetByteCount(text)} bytes, not {most}");
            using var _ = JsonDocument.Parse(text);
            return (text, gone);
        }
        string Of(int people, params string[] words) => string.Concat(words.Select(w => $",\"{w}\":[{string.Join(',', Enumerable.Range(0, people).Select(i => $"\"INVENTED{i:0000}\""))}]"));
        const string Counts = "\"v\":1,\"h\":[],\"ses\":5,\"lg\":9,\"lc\":4,\"hswn\":3,\"yk\":2,\"ud\":[2,\"x\",4],\"cx\":3,\"cl\":[4,1],\"cc\":2,\"rc\":5,\"fd\":[1,0,0],\"hd\":[1,0,0],\"kcr\":7,\"nh\":1,\"rpk\":1,\"animOn\":1,\"duo\":[\"x\",7,1,3,5,0,0]," +
            "\"dpw\":[[\"x\",1]],\"lx\":[[\"x\",0,1]],\"cyb\":[\"x\"],\"cyc\":[\"x\"],\"cyd\":[\"y\"],\"rpo\":[2,1,0,3.5,0.1],\"rph\":[\"x\",1,2],\"rpa\":1";
        string[] no = ["tx", "ntw", "nfl", "hn", "hx", "ln", "kyn", "cyn", "dpn", "dpt", "rtn", "animNo", "udn"], yes = ["hk", "ha", "lk", "kyk", "cyk", "dpk", "rtk", "tyk", "txo", "ntwo", "nflo"];
        // (one that fits: as it is. Then the longest first, no more than it takes)
        var state = "{" + Counts + Of(3, no) + Of(3, yes) + ",\"ll\":\"" + new string('l', 500) + "\",\"l\":\"" + new string('\u624b', 300) + "\",\"cr\":0.5}";
        var whole = Encoding.UTF8.GetByteCount(state);
        Is(wrong, "one that fits", Fit(state, whole).Text, state);
        Is(wrong, "a byte too long", string.Join(' ', Fit(state, whole - 1).Gone), "l");
        Is(wrong, "longer by more", string.Join(' ', Fit(state, whole - 1000).Gone), "l ll");
        // (what's agreed to only after all else, what's refused never)
        state = "{" + Counts + Of(20, no) + Of(60, yes) + ",\"cr\":0.5}";
        var (text, gone) = Fit(state, 7840);
        if(gone.Count < 2 || gone[0] != "cr" || gone.Skip(1).Except(yes).Any()) wrong.Add("agreed to by many: left out " + string.Join(' ', gone));
        foreach(var word in no) if(!text.Contains(Of(20, word))) wrong.Add($"agreed to by many: \"{word}\" isn't all there");
        // (more people refused than there's room for: fewer of them, never none)
        (text, _) = Fit("{" + Counts + Of(900, no.Except(["tx", "ntw", "nfl"]).ToArray()) + Of(8, "tx", "ntw", "nfl") + "}", 7840);
        using(var d = JsonDocument.Parse(text)) foreach(var word in no) if(!d.RootElement.TryGetProperty(word, out var list) || list.GetArrayLength() < 8) wrong.Add($"\"{word}\" gone with many refused"); else if(word is not ("tx" or "ntw" or "nfl")) Is(wrong, $"the newest in \"{word}\"", list[list.GetArrayLength() - 1].GetString(), "INVENTED0899");
        using(var d = JsonDocument.Parse("{" + Counts + "}")) foreach(var word in d.RootElement.EnumerateObject()) if(!text.Contains($"\"{word.Name}\":{word.Value.GetRawText()}")) wrong.Add($"\"{word.Name}\" gone with many refused");
        // (a shared animation without its word is over for good: shorter ones go before it)
        var (kept, went) = Fit("{" + Counts + ",\"anim\":\"" + new string('a', 2000) + "\",\"pm\":\"" + new string('p', 900) + "\"," + "\"sg\":\"" + new string('s', 900) + "\"}", 3500);
        Is(wrong, "an animation beside shorter ones", string.Join(' ', went), "pm");
        if(!kept.Contains("\"anim\"")) wrong.Add("the animation went first");
        // (whose hands you refuse, too many to say: everybody's, not fewer)
        using(var d = JsonDocument.Parse(Fit("{" + Counts + Of(400, "tx") + "}", 3000).Text)) Is(wrong, "too many whose hands are refused", d.RootElement.GetProperty("tx").GetRawText(), "[\"*\"]");
        using(var d = JsonDocument.Parse(Fit("{" + Counts + Of(400, "ntw") + ",\"nfl\":[]}", 3000).Text)) Is(wrong, "too many whose throws are refused, nobody's fluids", d.RootElement.GetProperty("ntw").GetRawText() + d.RootElement.GetProperty("nfl").GetRawText(), "[\"*\"][]");
        Is(wrong, "one nobody can read", Fit2("{\"v\":1,"), "{\"v\":1,");
        string Fit2(string of) => (string)trim.GetMethod("Fit", Headless.Any)!.Invoke(null, [of, 1, new List<string>()])!;
        check("too long even so: the longest goes first, then what's agreed to, never a refusal, a release or a count", wrong, "so it is");

        // (the same by way of all of it: a crowd refused, and an animation beside it)
        wrong = new();
        var (_, _, h) = Sent(0);
        for(var i = 0; i < 700; i++) h.Put("handsDenied", $"INVENTED{i:0000}", DateTime.UtcNow.AddHours(1));
        foreach(var (name, value) in new (string, object)[] { ("sentAt", DateTime.MinValue), ("lookedAt", 0L), ("sent", "") }) Headless.Set(h.Its("stateOut"), name, value);
        var sent = Wire.Sent(h);
        if(sent.Length == 0) wrong.Add("nothing sent");
        else {
            if(Encoding.UTF8.GetByteCount(sent) > 7950) wrong.Add($"{Encoding.UTF8.GetByteCount(sent)} bytes");
            var words = Words(sent);
            foreach(var word in new[] { "h", "hn", "ln", "lg", "lc", "nh", "ses", "cx", "cc", "ud", "animNo" }) if(!words.Contains(word)) wrong.Add($"\"{word}\" isn't there");
        }
        check("a crowd refused at once: it goes out", wrong, $"{Encoding.UTF8.GetByteCount(sent)} bytes");
    }

    /// <summary>Someone asking again and again, each time for another animation: one no to them, to the last.</summary>
    private static void Noes(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var remotes = (IDictionary)h.Get("remotes")!;
        h.Call("AnimRefuse|animationSync.AnimRefuse", remotes[Wire.OtherUid], 5);
        for(var token = 1; token <= 50; token++) h.Call("AnimRefuse|animationSync.AnimRefuse", remotes[Wire.PalUid], token);
        h["animPluginAt|animationSync.animPluginAt"] = Environment.TickCount64;
        Is(wrong, "said", h.Call("AnimState|animationSync.AnimState"), $",\"animOn\":1,\"animNo\":[[\"{Wire.OtherUid}\",5],[\"{Wire.PalUid}\",50]]");
        check("one asking for fifty animations: one no, to the last", wrong, "so it is");
    }

    // The no has stopped going out, but the pair can still come back with the same invitation or another one.
    private static void AnimBack(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        h["syncUid"] = "TESTASELF4";
        var remotes = (IDictionary)h.Get("remotes")!;
        var events = new List<string>();
        var gate = Headless.Field(h.Its("animationSync").GetType(), "ipcAnimReceived")!;
        h["animationSync.ipcAnimReceived"] = StandIn.Make(gate.FieldType, new Dictionary<string, StandIn.Answer> {
            ["SendMessage"] = (_, args) => { events.Add($"{args[1]} {args[2]}"); return null; }
        });
        string Hear(int token) {
            Wire.Hear(h, Wire.PalUid, $"{{\"h\":[],\"anim\":[[\"TESTASELF4\"],{token},\"Invented\",\"data\"]}}");
            h["animationSync.animPluginAt"] = Environment.TickCount64;
            h.Call("animationSync.UpdateAnimSync");
            return (string)h.Call("animationSync.AnimState")!;
        }
        string No(int token) => $",\"animOn\":1,\"animNo\":[[\"{Wire.PalUid}\",{token}]]";
        const string Quiet = ",\"animOn\":1";
        h.Call("animationSync.AnimDeny", remotes[Wire.PalUid], 5);
        h.Put("animationSync.animNo", new object[] { Wire.PalUid, 5 }, -1L);
        h.Put("animationSync.animMuted", Wire.PalUid, long.MaxValue, Wire.OtherUid, -1L);
        h.Put("animationSync.animNames", Wire.PalUid, "away", Wire.OtherUid, "here");
        remotes.Remove(Wire.PalUid);
        var names = (IDictionary)h.Get("animationSync.animNames")!;
        h["animationSync.animMine"] = Headless.New("AnimTold", ("To", new[] { Wire.PalUid }));
        h["animationSync.animPluginAt"] = Environment.TickCount64;
        h.Call("animationSync.UpdateAnimSync");
        Is(wrong, "name while waiting for them", names[Wire.PalUid], "away");
        h["animationSync.animMine"] = null;
        h.Call("animationSync.UpdateAnimSync");
        Is(wrong, "mutes still in force", ((IDictionary)h.Get("animationSync.animMuted")!).Count, 1);
        Is(wrong, "name after it's over", names[Wire.PalUid], null);
        Is(wrong, "other pair still here", names[Wire.OtherUid], "here");
        Is(wrong, "no lost while away", h.Call("animationSync.AnimState"), Quiet);
        Is(wrong, "same invitation after reconnecting", Hear(5), No(5));
        h.Put("animationSync.animNo", new object[] { Wire.PalUid, 5 }, -1L);
        Is(wrong, "still on the same connection", Hear(5), Quiet);
        Is(wrong, "next invitation while muted", Hear(6), No(6));

        remotes.Remove(Wire.PalUid);
        h.Put("animationSync.animNo", new object[] { Wire.PalUid, 6 }, -1L);
        h.Put("animationSync.animMuted");
        Is(wrong, "no lost long enough for the mute to end", Hear(6), No(6));
        h.Put("animationSync.animNo", new object[] { Wire.PalUid, 6 }, -1L);
        h.Call("animationSync.AnimPass", remotes[Wire.PalUid], Headless.New("AnimTold", ("Token", 7), ("Data", "data")));
        h.Put("animationSync.animOpen");
        h.Put("animationSync.animMuted", Wire.PalUid, long.MaxValue);
        remotes.Remove(Wire.PalUid);
        Is(wrong, "an earlier yes, even if muted now", Hear(7), Quiet);
        Is(wrong, "handed on once", string.Join(", ", events), "7 data");
        check("an invitation after reconnecting: a lost no sent once, a yes left alone", wrong, "so it is");
    }

    // ---- theirs

    private static void Heard(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        h["syncUid"] = "TESTASELF4";
        var said = new List<string>();
        Headless.Answer("IPluginLog.Warning", args => { said.Add(string.Join(" | ", args.OfType<string>())); return null; });
        var remotes = (IDictionary)h.Get("remotes")!;
        var remote = remotes[Wire.PalUid]!;
        var usual = "{\"v\":1,\"h\":[],\"lg\":3,\"lc\":1}";
        Wire.Hear(h, Wire.PalUid, usual);
        // (what a few of its parts keep theirs in taken away: reading them fails)
        var broken = new[] { "Carry", "FreeSwing", "TouchDenies" };
        foreach(var field in broken) Headless.Set(remote, field, null);
        const string All = "{\"v\":1,\"h\":[{\"s\":0,\"z\":0,\"to\":\"self\"}],\"hn\":[\"TESTASELF4\"],\"ln\":[\"TESTASELF4\"],\"nh\":1,\"lg\":4,\"lc\":2,\"cr\":0.5,\"tx\":[\"invented\"],\"cys\":[],\"few\":[1,1],\"kc\":0,\"cc\":2}";
        for(var i = 0; i < 3; i++) Wire.Hear(h, Wire.PalUid, All);
        foreach(var (field, value) in new (string, object)[] { ("DeniesMe", true), ("LeashDeniesMe", true), ("HairOff", true), ("LetGoCount", 4), ("ClaimCount", 2), ("KissCrouch", false), ("CleanCount", 2) }) Is(wrong, field, Of(remote, field), value);
        if(((Array)Of(remote, "Wanted")!).GetValue(0) == null) wrong.Add("their hand isn't taken");
        Is(wrong, "crouched", Show.Value(Of(remote, "Crouch")), "0.5");
        var lines = said.Where(l => l.Contains("couldn't be read")).ToArray();
        Is(wrong, "lines in the log", lines.Length, broken.Length);
        Wire.Hear(h, Wire.OtherUid, All);
        Is(wrong, "lines for one with nothing broken", said.Count(l => l.Contains("couldn't be read")), broken.Length);
        // (a pair emote nobody can read - half a character for a name: their no to an animation and their sign are still taken)
        Wire.Hear(h, Wire.OtherUid, "{\"v\":1,\"h\":[],\"duo\":[\"\\ud800\",1,0,0,1,0,0],\"animNo\":[[\"TESTASELF4\",5]],\"hsg\":[1,1,0,0,0,0,0]}");
        var other = remotes[Wire.OtherUid]!;
        Is(wrong, "their no to an animation, beside a pair emote that can't be read", ((Array)Of(Of(other, "Anim"), "No")!).Length, 1);
        if(Of(other, "RaisedSign") == null) wrong.Add("their sign isn't taken beside a pair emote that can't be read");
        Is(wrong, "lines with that one", said.Count(l => l.Contains("pair emote couldn't be read")), 1);
        // (a broken name among their picks for each hand: the old pick for everyone still comes through)
        Wire.Hear(h, Wire.OtherUid, """{"v":1,"h":[],"hps":3,"hpa":42.125,"hpp":{"first":[1,2],"\ud800":[2,3]}}""");
        Is(wrong, "no partial hand picks", Of(other, "HoldPoses"), null);
        Is(wrong, "their old step", Of(other, "HoldPoseStep"), 3);
        Is(wrong, "when they picked it", Of(other, "HoldPoseAt"), 42.125);
        check("a part that can't be read: the rest is taken, what's refused and let go of first, one line for each", wrong, string.Join("; ", lines.Select(l => l.Trim())));

        // (their "hx", hands ticked off again there: your own tick for them isn't theirs to take away any more)
        wrong = new();
        h = Wire.Start();
        h["syncUid"] = "TESTASELF4";
        var ticked = Headless.New("SyncPair", ("Uid", Wire.PalUid), ("HandsOk", true));
        h["SyncPairs"] = new[] { ticked };
        Wire.Hear(h, Wire.PalUid, "{\"v\":1,\"h\":[],\"hx\":[\"TESTASELF4\"]}");
        Is(wrong, "hands ticked", Of(ticked, "HandsOk"), true);
        check("a pair ticks holding hands off: yours stays ticked", wrong, "so it does");

        // (what's too much to say is not said: no count of theirs done over again when it's back, nothing of theirs refused or let go of)
        wrong = new();
        h = Wire.Start();
        h["syncUid"] = "TESTASELF4";
        remote = ((IDictionary)h.Get("remotes")!)[Wire.PalUid]!;
        string State(string message) { using var d = JsonDocument.Parse(message); return d.RootElement.GetProperty("d").GetRawText(); }
        Wire.Hear(h, Wire.PalUid, State(Sent(0).State));
        string Asked() => string.Join(", ", new[] { "cleanAsked|keptFluid.cleanAsked", "climaxAsked", "remoteClimaxes", "remoteHoleDrips|drips.remoteHoleDrips", "remoteFluidStarts|jets.remoteFluidStarts" }.Select(q => $"{((ICollection)h.Get(q)!).Count} {q}"));
        var (before, asked) = (Counts(remote), Asked());
        var least = Sent(6900).State;
        if(least.Length == 0) wrong.Add("nothing sent"); else { Wire.Hear(h, Wire.PalUid, State(least)); if(Words(least).Contains("jg")) wrong.Add("nothing left out"); }
        Is(wrong, "counts", Counts(remote), before);
        Is(wrong, "asked for", Asked(), asked);
        // (and with the longest of the rest left out, then all of it back)
        foreach(var length in new[] { 9000, 0 }) {
            Wire.Hear(h, Wire.PalUid, State(Sent(length).State));
            Is(wrong, $"counts, {length}", Counts(remote), before);
            Is(wrong, $"asked for, {length}", Asked(), asked);
        }
        check("a state with looks left out, heard: no count of theirs moves", wrong, before);
    }
    private static string Counts(object remote) => string.Join(", ", new[] { "LetGoCount", "ClaimCount", "CleanCount", "ClimaxCount", "YankCount", "UndressCount", "HoldChainCount", "HairOff" }.Select(f => $"{f} {Show.Value(Of(remote, f))}"));

    // ---- what a pair says they have

    private static void PropsByNumber(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var remote = ((IDictionary)h.Get("remotes")!)[Wire.PalUid]!;
        void Hear(string words, int count, bool ask) {
            Wire.Hear(h, Wire.PalUid, $$"""{"v":1,"h":[],{{words}}}""");
            Is(wrong, words, ((IList)Of(remote, "RpProps")!).Count, count);
            Is(wrong, $"asked again after {words}", h.Call("RpState|propWords.RpState", 0), ask ? ",\"rpa\":1" : "");
        }
        const string Glass = """[7,"rp_wine",-1,0.5,0,0,-1,0,0,0.4,0,0.1,101,5,80,0,0,0,0,0,0,0,0,0]""";
        Hear($"\"rpp\":[{Glass}]", 1, false);
        Hear("\"rpk\":1", 1, false);
        Hear("\"rps\":[8]", 0, true);   // (7 gone, the description of 8 lost)
        Hear("\"rps\":[7]", 0, true);   // (7 back by number alone: the old glass mustn't come with it)
        Hear($"\"rps\":[7,7],\"rpd\":[{Glass}]", 1, false);
        Hear("\"rps\":[7]", 1, false);
        check("a pair's prop gone and back by number waits for its description again", wrong, "one glass");
    }

    private static void HandedOver(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        Wire.Ready(h);
        var me = Headless.Someone("Self", 0, new(100, 5, 80));
        var pal = Headless.Someone("One", 2, new(101, 5, 80));
        var other = Headless.Someone("Two", 4, new(99, 5, 80));
        Headless.Around(me, pal, other);
        foreach(var who in new[] { me, pal, other }) Body.Give(who.Address, who.Position);
        var remotes = (IDictionary)h.Get("remotes")!;
        Headless.Set(remotes[Wire.PalUid]!, "Owner", pal.Address);
        Headless.Set(remotes[Wire.OtherUid]!, "Owner", other.Address);
        Is(wrong, "a hand to give it to", h.Call("propHands.RpTrack", pal.Address, false), true);

        void Nothing() {
            Wire.Hear(h, Wire.PalUid, """{"v":1,"h":[]}""");
            Wire.Hear(h, Wire.OtherUid, """{"v":1,"h":[]}""");
            h.Call("UpdateRpPairs|propWords.UpdateRpPairs");
        }
        // (both at once, in their hand too: the same count, the lower host has it - put down, it stays whose it was)
        void Both(string what, int count, int host, bool mine, bool had = false) {
            h["RpLetIn"] = false;
            var item = h.Call("propDoings.Equip", me.Address, 0, "rp_wine", .75f) ?? throw new InvalidOperationException($"No glass: {h.Get("propDoings.rpSaid")}");
            Headless.Set(item, "Shown", true);
            Headless.Set(item, "Touched", 2);
            if(had) Headless.Set(item, "StillSay", new HashSet<string> { Wire.PalUid });
            var row = JsonNode.Parse((string)h.Call("RpTell|propWords.RpTell", h.Get("props.scene"), item)!)!.AsArray();
            (row[2], row[31], row[32]) = (1, count, (int)Of(item, "Host")! + host);
            Wire.Hear(h, Wire.PalUid, $$"""{"v":1,"h":[],"rpp":[{{row.ToJsonString()}}]}""");
            h.Call("UpdateRpPairs|propWords.UpdateRpPairs");
            Is(wrong, what, Of(item, "From"), mine ? "" : Wire.PalUid);
            if(mine) {
                var id = (long)Of(Of(item, "P"), "Id")!;
                Is(wrong, $"{what}, its count", Of(item, "Touched"), count > 2 ? count + 1 : 2);
                h.Call("props.scene.Put", id, new Vector3(100, 5, 80.5f), 0f);
                h.Call("UpdateRpPairs|propWords.UpdateRpPairs");
                Is(wrong, $"{what}, put down", Of(item, "From"), "");
            }
            Is(wrong, $"{what}, just one glass", ((IDictionary)h.Get("props.items")!).Count, 1);
            h.Call("props.Remove", (long)Of(Of(item, "P"), "Id")!);
            Nothing();
        }

        // (a glass of yours in your hand, and a pair saying again and again that it's theirs)
        (object Item, Action<int> Claim) Yours() {
            h["RpLetIn"] = false;
            var item = h.Call("propDoings.Equip", me.Address, 0, "rp_wine", .75f) ?? throw new InvalidOperationException($"No glass: {h.Get("propDoings.rpSaid")}");
            Headless.Set(item, "Shown", true);
            Headless.Set(item, "Touched", 2);
            var row = JsonNode.Parse((string)h.Call("RpTell|propWords.RpTell", h.Get("props.scene"), item)!)!.AsArray();
            row[2] = 1;
            return (item, count => {
                row[31] = count;
                Wire.Hear(h, Wire.PalUid, $$"""{"v":1,"h":[],"rpp":[{{row.ToJsonString()}}]}""");
                h.Call("UpdateRpPairs|propWords.UpdateRpPairs");
            });
        }
        // (they say no each time: it doesn't go on for ever)
        void Again() {
            var (item, claim) = Yours();
            int Refused(int most) { for(var i = 0; i < most; i++) { claim((int)Of(item, "Touched")! + 1); if((string)Of(item, "From")! != "") return i; } return most; }
            Is(wrong, "refused three times", Refused(3), 3);
            var gone = remotes[Wire.PalUid];
            h.Call("remoteStates.Drop|DropRemote", Wire.PalUid);
            remotes[Wire.PalUid] = gone;
            Headless.Set(gone!, "Owner", pal.Address);   // (seen again)
            Is(wrong, "they left and are back: refused five times more, then it's theirs", Refused(20), 5);
            Is(wrong, "...and just one glass", ((IDictionary)h.Get("props.items")!).Count, 1);
            h.Call("props.Clear");
            Nothing();
        }
        // (the highest count there can be: above it no plugin would read yours)
        void Highest() {
            var (item, claim) = Yours();
            var key = Of(item, "Key");
            claim(999_999);
            Is(wrong, "the highest count: still yours", Of(item, "From"), "");
            Is(wrong, "...under another name", Equals(Of(item, "Key"), key), false);
            Is(wrong, "...counted from the start", Of(item, "Touched"), 0);
            using var told = JsonDocument.Parse((string)h.Call("RpTell|propWords.RpTell", h.Get("props.scene"), item)!);
            Is(wrong, "...and others can read it", h.Call("ReadRpProp|propWords.ReadRpProp", told.RootElement) != null, true);
            h.Call("props.Clear");
            Nothing();
        }

        void Glass(bool withdraw) {
            h["RpLetIn"] = false;
            var item = h.Call("propDoings.Equip", me.Address, 0, "rp_wine", .75f) ?? throw new InvalidOperationException($"No glass: {h.Get("propDoings.rpSaid")}");
            var id = (long)Of(Of(item, "P"), "Id")!;
            Headless.Set(item, "Shown", true);
            Headless.Set(item, "Touched", 2);
            var row = JsonNode.Parse((string)h.Call("RpTell|propWords.RpTell", h.Get("props.scene"), item)!)!.AsArray();
            row[2] = 1;   // (their other hand)
            void Claim(string what, string uid, int count, nint owner) {
                row[31] = count;
                Wire.Hear(h, uid, $$"""{"v":1,"h":[],"rpp":[{{row.ToJsonString()}}]}""");
                h.Call("UpdateRpPairs|propWords.UpdateRpPairs");
                Is(wrong, what, ReferenceEquals(h.Call("props.Held", owner, owner == me.Address ? 0 : 1), item), true);
                Is(wrong, $"{what}, just one glass", ((IDictionary)h.Get("props.items")!).Count, 1);
            }

            if(!withdraw) Claim("never offered", Wire.PalUid, 8, me.Address);
            Is(wrong, "held out", h.Call("props.scene.HoldOut", (long)me.Address, id, (long)pal.Address, true), true);
            if(withdraw) {
                Is(wrong, "called off", h.Call("props.scene.NotNow", id), true);
                Claim("too late", Wire.PalUid, 9, me.Address);
                Is(wrong, "too late: above theirs", Of(item, "Touched"), 10);
                h["RpLetIn"] = true;
                Claim("allowed without an offer", Wire.PalUid, 11, pal.Address);
            } else {
                Wire.Hear(h, Wire.PalUid, $$"""{"v":1,"h":[],"rps":[{{id}}]}""");
                h.Call("UpdateRpPairs|propWords.UpdateRpPairs");
                Is(wrong, "an old claim repeated by number", ReferenceEquals(h.Call("props.Held", me.Address, 0), item), true);
                Is(wrong, "nothing asked for again", Of(remotes[Wire.PalUid], "RpMissesFrom"), 0L);
                Claim("offered to someone else", Wire.OtherUid, 12, me.Address);
                Claim("an older count", Wire.PalUid, 1, me.Address);
                Claim("offered, newer count", Wire.PalUid, 14, pal.Address);
                Claim("the same again", Wire.PalUid, 14, pal.Address);
                Claim("between two others", Wire.OtherUid, 15, other.Address);
            }
            h.Call("props.Remove", id);
        }
        Glass(false);
        Nothing();
        Glass(true);
        Nothing();
        Both("both at once, their host first", 2, -1, false);
        Both("both at once, yours first", 2, 1, true);
        Both("a higher count", 5, -1, true);
        Both("taken from them, and they keep it", 5, 1, false, had: true);
        Again();
        Highest();
        check("a pair takes the same glass only while it's held out to them or allowed", wrong, "offers, counts and a third hand");
    }

    // (gone and back between two frames: the same code needn't mean the same character)
    private static void Back(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        const string uid = Wire.PalUid;
        using var state = JsonDocument.Parse("{\"d\":{\"v\":1,\"h\":[]}}");
        foreach(var same in new[] { true, false }) {
            var h = Wire.Start();
            var remotes = (IDictionary)h.Get("remotes")!;
            var pal = (nint)Of(remotes[uid], "Owner")!;
            var back = same ? pal : (nint)Of(remotes[Wire.OtherUid], "Owner")!;
            h.Call("ReceiveState", uid, pal, state.RootElement);
            foreach(var once in new[] { "carryOnce", "lewdOnce", "dpsOnce", "toyOnce", "remoteToyOnce" }) h.Put(once, uid);
            var spots = (HashSet<(string, int, bool)>)h.Get("dpsOnceFor")!;
            spots.Add((uid, 0, false));
            Headless.Answer("IClientState.IsLoggedIn", _ => true);
            try { h.Call("remoteStates.Drop|DropRemote", uid); }
            finally { StandIn.Answers.TryRemove("IClientState.IsLoggedIn", out _); }
            h.Call("ReceiveState", uid, back, state.RootElement);
            var who = same ? "same character" : "another character";
            Is(wrong, $"{who}, 18+", h.Call("LewdOk", uid), same);
            Is(wrong, $"{who}, toy", h.Call("ToyOkFrom", remotes[uid]), false);
            Is(wrong, $"{who}, remote", h.Call("RemoteToyAccepted", uid), false);
            // (a new yes for another spot mustn't bring the old one back)
            if(!same) { h.Put("dpsOnce", uid); spots.Add((uid, 1, false)); }
            Is(wrong, $"{who}, first spot", h.Call("DpsAcceptedFor", remotes[uid], 0, false), same);
        }
        check("back under the same code: only the same character gets the once kept for them", wrong, "so it is");
    }

    // (GPose: two hold hands both ways round, and a way is picked in the one row, then in the other)
    private static void PosedHands(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        nint one = 0x7100, two = 0x7200;
        int Kind(params (nint Giver, nint Receiver, int Step)[] picks) {
            var h = Wire.Start();
            foreach(var (giver, receiver, step) in picks) h.Call("holdPoses.SceneHoldPickSet", giver, receiver, step);
            var kind = (int)h.Call("holdPoses.KindFor", one, two, false)!;
            Is(wrong, "the same seen from the other", h.Call("holdPoses.KindFor", two, one, false), kind);
            return kind;
        }
        Is(wrong, "picked last, the other way round", Kind((one, two, 3), (two, one, 1)), Kind((one, two, 1)));
        Is(wrong, "...and back again", Kind((two, one, 1), (one, two, 3)), Kind((one, two, 3)));
        check("two posed holding hands: the way picked last, whichever row it was picked in", wrong, "so it is");
    }

    // ---- other plugins

    private static void Ipc(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        object? Ask(string name, params object[] args) => h.Ipc["GrabbySlappy.Dps." + name].Answers!.DynamicInvoke(args);
        var pose = (IList)h.Get("dpsPose|posedDps.dpsPose")!;
        foreach(var here in new[] { false, true }) {
            Headless.Answer("IFramework.IsInFrameworkUpdateThread", _ => here);
            var on = here ? "on the game's thread" : "on another";
            h["DpsOn"] = false;
            Ask("TurnOn");
            Is(wrong, $"turned on, {on}", Ask("IsOn"), here);
            pose.Clear();
            pose.Add(pose.GetType().GetGenericArguments()[0] is { IsValueType: true } of ? Activator.CreateInstance(of) : null);
            Is(wrong, $"added, {on}", Ask("Pose.Add", 201, 202, 0), false);   // (nobody there: no, either way)
            Is(wrong, $"removed, {on}", Ask("Pose.Remove", 201, 202, 0), false);
            if(!here) Is(wrong, $"pairs, {on}", ((ICollection)Ask("Pose.Pairs")!).Count, 0);
            Ask("Pose.Clear");
            Is(wrong, $"left after a clear, {on}", pose.Count, here ? 0 : 1);
        }
        StandIn.Answers.TryRemove("IFramework.IsInFrameworkUpdateThread", out _);
        check("the first IPC calls from another thread: nothing changed, nothing told", wrong, "as they were on the game's own");
    }

    // ---- what waits for the bone update

    private static void Queues(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        for(var n = 1; n <= 100; n++) Wire.Hear(h, Wire.PalUid, $"{{\"v\":1,\"h\":[],\"cc\":{n},\"hd\":[{n},{(n > 99 ? 1 : 0)},0],\"lq\":[{n},{(n > 99 ? 1 : 0)}{string.Concat(Enumerable.Repeat(",0", 18))}]}}");
        Is(wrong, "cleaned", ((ICollection)h.Get("cleanAsked|keptFluid.cleanAsked")!).Count, 32);
        var drips = ((IEnumerable)h.Get("remoteHoleDrips|drips.remoteHoleDrips")!).Cast<object>().ToArray();
        Is(wrong, "dripping", drips.Length, 32);
        if(drips.Length > 0) Is(wrong, "the last of them kept", ((System.Runtime.CompilerServices.ITuple)drips[^1])[1], 1);
        var starts = ((IEnumerable)h.Get("remoteFluidStarts|jets.remoteFluidStarts")!).Cast<object>().ToArray();
        Is(wrong, "started", starts.Length, 32);
        if(starts.Length > 0) Is(wrong, "the last of them kept (milk)", ((System.Runtime.CompilerServices.ITuple)starts[^1])[1], true);
        check("cleaned, dripping and starting over and over with nobody taking it: 32 wait, the newest", wrong, "so they do");

        // (with what they had on them shown here: each clean takes it off)
        wrong = new();
        h = Wire.Start();
        Wire.Hear(h, Wire.PalUid, "{\"v\":1,\"h\":[],\"cc\":0}");
        Headless.Set(((IDictionary)h.Get("keptFluidSync.keptSyncIn")!)[Wire.PalUid]!, "HandedOwner", 5u);
        for(var n = 1; n <= 400; n++) Wire.Hear(h, Wire.PalUid, $"{{\"v\":1,\"h\":[],\"cc\":{n}}}");
        Is(wrong, "waiting", ((ICollection)h.Get("keptSyncGot|keptFluidSync.keptSyncGot")!).Count, 256);
        check("cleaned over and over, what was on them to be taken off: 256 wait", wrong, "so they do");
    }

    private static void KeptPages(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var incoming = (IDictionary)h.Get("keptFluidSync.keptSyncIn")!;
        object? Kept(string field) => Of(incoming[Wire.PalUid], field);
        void Page(int version, int page, int pages, byte[] bytes) => Wire.Hear(h, Wire.PalUid, JsonSerializer.Serialize(new {
            v = 1, h = Array.Empty<int>(), kcv = new[] { 1, version },
            kcp = new object[] { 1, version, page, pages, 201, 40, 0, new[] { "cumshot/silver|112233" }, bytes }
        }));

        // (76 blobs a page, each 19 bytes without a second anchor)
        var data = new byte[76 * 19];
        for(var i = 0; i < data.Length; i += 19) data[i] = 1;
        Page(7, 0, 25, data);
        Is(wrong, "more than 24 pages", ((IDictionary)Kept("Got")!).Count, 0);
        foreach(var page in new[] { 3, 0, 3, 1 }) Page(8, page, 4, data);
        Is(wrong, "three different pages", ((IDictionary)Kept("Got")!).Count, 3);
        Is(wrong, "one twice, one missing", Kept("Done"), null);
        Page(8, 2, 4, data);
        var whole = Kept("Done");
        Is(wrong, "304 blobs over four pages", whole == null ? 0 : ((ICollection)Of(whole, "BlobsAre")!).Count, 300);
        Page(9, 0, 2, data);
        Page(9, 1, 2, data[..^1]);
        Is(wrong, "a blob cut short", Kept("Unreadable"), 9);
        Is(wrong, "last whole set still there", Kept("Done"), whole);
        Page(10, 0, 2, data);
        h.Call("remoteStates.Drop|DropRemote", Wire.PalUid);
        Page(10, 1, 2, data);
        Is(wrong, "pages across a reconnect", Kept("Done"), null);
        Is(wrong, "only the page since reconnecting", ((IDictionary)Kept("Got")!).Count, 1);
        check("a pair's kept pages out of order, too many or cut short", wrong, "only whole sets taken");
    }

    // ---- holding hands

    private static void HoldPicks(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var me = ((IGameObject)h.Call("SelfActor")!).Address;
        var pal = (nint)Of(((IDictionary)h.Get("remotes")!)[Wire.PalUid], "Owner")!;
        var ident = Headless.MyIdent();
        // (my pick is step 1, theirs step 2. Without times the steps add up)
        foreach(var (mine, theirs, side, facing) in new[] { (20, 10, 0, 3), (10, 20, 1, 4), (20, 20, 1, 4), (0, 0, 2, 5) }) {
            h.Put("holdPoses.myHoldPoses", pal, new object[] { 1, (double)mine });
            Wire.Hear(h, Wire.PalUid, $$"""{"v":1,"hpp":{"{{ident}}":[2,{{theirs}}]},"h":[]}""");
            foreach(var (a, b) in new[] { (me, pal), (pal, me) }) {
                Is(wrong, $"side by side at {mine} and {theirs}", h.Call("holdPoses.KindFor", a, b, false), side);
                Is(wrong, $"face to face at {mine} and {theirs}", h.Call("holdPoses.KindFor", a, b, true), facing);
            }
        }
        check("both hands agree on the pose even when the picks come together", wrong, "the same way round for both");
    }

    private static void BusyHand(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        Wire.Wave(h);
        var hands = (Array)h.Get(Headless.OwnHands)!;
        var pal = (nint)Of(hands.GetValue(0), "Actor")!;
        var me = ((IGameObject)h.Call("SelfActor")!).Address;
        var grab = Headless.New("HandHold", ("Side", 1), ("Actor", pal), ("Zone", Wire.Zone("Hair")));
        hands.SetValue(grab, 1);
        Is(wrong, "one hand held, the other in their hair", h.Call("holds.SetBothHands", pal, true), false);
        h.Call("holds.SetBothHands", pal, false);
        Is(wrong, "back to one leaves the grab alone", Of(grab, "Releasing"), false);

        hands.SetValue(null, 1);
        Is(wrong, "the other hand free", h.Call("holds.SetBothHands", pal, true), true);
        Is(wrong, "both hands joined", h.Call("holds.HoldsBoth", me, pal), true);
        h.Call("holds.Park", 1, hands.GetValue(1));
        hands.SetValue(grab, 1);
        hands.SetValue(null, 0);
        Is(wrong, "their hand still put aside", h.Call("holds.HoldSlotOf", 1), pal);
        h.Call("handInHand.SwapHoldSlots|SwapHoldSlots");
        Is(wrong, "swapping with a hand put aside", hands.GetValue(0) == null && hands.GetValue(1) == grab, true);

        var remote = ((IDictionary)h.Get("remotes")!)[Wire.OtherUid]!;
        Headless.Set(remote, "HoldChainCount", 0);
        h.Put("byIdent", "invented", pal);
        using var said = JsonDocument.Parse("""{"hswn":1,"hsw":"invented"}""");
        h.Call("handInHand.ReceiveHoldChain|ReceiveHoldChain", remote, said.RootElement);
        Is(wrong, "their swap leaves the grab in place", hands.GetValue(1) == grab && Of(grab, "Releasing") is false, true);
        check("a grab on the same person stays in its hand through a change of pose or sides", wrong, "so it does");
    }

    // ---- swapping places along a chain

    /// <summary>One you hold hands with swaps places with somebody else, again and again: how often your hand goes along.</summary>
    private static void Swaps(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var remote = ((IDictionary)h.Get("remotes")!)[Wire.OtherUid]!;
        var pal = (nint)Of(((IDictionary)h.Get("remotes")!)[Wire.PalUid], "Owner")!;
        h.Put("byIdent", "invented", pal);
        var n = 0;
        bool Swap() {
            Wire.Wave(h);   // (your hand on the pair's)
            ((Array)h.Get(Headless.OwnHands)!).SetValue(null, 1);
            using var said = JsonDocument.Parse($"{{\"hswn\":{++n},\"hsw\":\"invented\"}}");
            h.Call("handInHand.ReceiveHoldChain|ReceiveHoldChain", remote, said.RootElement);
            Is(wrong, $"the count of theirs, {n}", Of(remote, "HoldChainCount"), n);
            return (nint)Of(((Array)h.Get(Headless.OwnHands)!).GetValue(0), "Actor")! != pal;
        }
        Headless.Set(remote, "HoldChainCount", 0);
        // (one after the other as somebody clicks: each is taken)
        for(var i = 0; i < 6; i++) {
            if(i > 0) Headless.Set(remote, "HoldSwapsFrom", ((DateTime)Of(remote, "HoldSwapsFrom")!).AddSeconds(-.5));
            if(!Swap()) wrong.Add($"swap {i + 1} at two a second isn't taken");
        }
        Headless.Set(remote, "HoldSwapsFrom", DateTime.MinValue);
        Is(wrong, "of a hundred at once", Enumerable.Range(0, 100).Count(_ => Swap()), 3);
        Headless.Set(remote, "HoldSwapsFrom", DateTime.MinValue);
        if(!Swap()) wrong.Add("none is taken a second after");
        check("swapping places in a chain over and over: three a second, each by itself as ever", wrong, "so it is");
    }

    private static void SwapWithYou(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var me = ((IGameObject)h.Call("SelfActor")!).Address;
        var remote = ((IDictionary)h.Get("remotes")!)[Wire.PalUid]!;
        var pair = Headless.New("SyncPair", ("Uid", Wire.PalUid), ("HandsOk", true));
        h["SyncPairs"] = new[] { pair };
        h.Put("byIdent", "you", me);
        Headless.Set(remote, "AcceptsMe", true);
        Wire.Wave(h);
        var hands = (Array)h.Get(Headless.OwnHands)!;
        var other = hands.GetValue(1)!;
        void Swap(int count, string what, bool letGo) {
            using var said = JsonDocument.Parse($"{{\"hswn\":{count},\"hsw\":\"you\"}}");
            h.Call("handInHand.ReceiveHoldChain|ReceiveHoldChain", remote, said.RootElement);
            Is(wrong, what, Of(other, "Releasing"), letGo);
        }
        hands.SetValue(null, 0);
        Swap(1, "both ticked, hands apart", false);
        Headless.Set(pair, "HandsOk", false);
        var left = Headless.Kind("ZoneDef")!.GetMethod("HandZone")!.Invoke(null, [0]);
        Headless.HandItems(remote).SetValue(Headless.New("HandHold", ("Actor", me), ("Zone", left)), 0);
        Swap(2, "their hand on yours, still asking", false);
        Headless.Set(pair, "HandsOk", true);
        Swap(2, "the same swap after accepting", false);
        Swap(3, "their hand on yours, agreed", true);

        // (you took their hand before they went over to a copy)
        var pal = (nint)Of(remote, "Owner")!;
        var copy = Headless.Someone("Copy", 6, default).Address;
        h.Put("npcClones|companions.npcClones", Headless.New("NpcClone", ("Clone", copy), ("Pair", true), ("Original", pal), ("Swapped", true)));
        Headless.Set(remote, "Owner", copy);
        Headless.Set(remote, "HoldSwapsFrom", DateTime.MinValue);
        Headless.HandItems(remote).SetValue(null, 0);
        Wire.Wave(h);
        hands = (Array)h.Get(Headless.OwnHands)!;
        other = hands.GetValue(1)!;
        Swap(4, "your hand on theirs, now a copy", true);
        Is(wrong, "their hand moved to your other side", Of(hands.GetValue(1), "Actor"), pal);

        Wire.Wave(h);
        hands = (Array)h.Get(Headless.OwnHands)!;
        h.Call("holds.Park", 1, hands.GetValue(1));
        other = Headless.New("HandHold", ("Side", 1), ("Actor", pal), ("Zone", Wire.Zone("Hair")));
        hands.SetValue(other, 1);
        Swap(5, "the other hand busy with a grab", false);
        Is(wrong, "their hand can't move onto the grab", hands.GetValue(1) == other, true);
        check("a swap with you: your other hand lets go only for someone you hold hands with", wrong, "so it does");
    }
}
