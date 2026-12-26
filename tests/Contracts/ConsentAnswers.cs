using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;

namespace GrabbySlappy.Tests;

// Each choice on its own: a yes to one thing can cover others. Wire's asked.* cases have the words sent back.
internal static class ConsentAnswers {
    private const string Uid = Wire.PalUid;
    private static object Pair(Headless h, string uid = Uid) => ((IDictionary)h.Get("remotes")!)[uid]!;

    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        Ticks(wrong);
        Always(wrong);
        Hands(wrong);
        Once(wrong);
        check("what each tick and each once lets a pair do", wrong, "only what was agreed");
        wrong = new();
        Back(wrong);
        Questions(wrong);
        Requests(wrong);
        check("questions in turn, a lost connection and an answer too late", wrong, "each answer stays with its request");
    }

    private static void Expect(List<string> wrong, string what, object? got, object wanted) {
        if(!Equals(got, wanted)) wrong.Add($"{what}: got [{got}], wanted [{wanted}]");
    }

    private static string Allowed(Headless h) {
        var r = Pair(h);
        var yes = new List<string>();
        bool For(string method) => (bool)h.Call(method, Uid)!;
        bool Leash(bool balloon = false, bool crotch = false) {
            Headless.Set(r, "WantedLeashes", new[] { Headless.New("WantedLeash", ("To", "me"), ("Balloon", balloon), ("Crotch", crotch)) });
            return (bool)h.Call("LeashAccepted", r, "me")!;
        }
        if(For("IAcceptHands")) yes.Add("hands");
        if(Leash()) yes.Add("leash");
        if(Leash(crotch: true)) yes.Add("leash18");
        if(Leash(balloon: true)) yes.Add("balloon");
        if(For("CarryAccepted")) yes.Add("carry");
        if(For("TailDragAccepted")) yes.Add("tail");
        if(For("LewdOk")) yes.Add("18+");
        if(For("KissAccepted") && !For("KissOff")) yes.Add("kiss");
        if(For("UndressWhitelisted")) yes.Add("undress");
        if((bool)h.Call("DpsAcceptedFor", r, 0, false)!) yes.Add("DPS");
        if((bool)h.Call("DpsOkFrom", r)!) yes.Add("stroke");
        if((bool)h.Call("ToyOkFrom", r)!) yes.Add("toy");
        if(For("RemoteToyAccepted")) yes.Add("remote");
        if(For("PairTouchAllowed")) yes.Add("touch");
        return string.Join(' ', yes);
    }

    private static void Ticks(List<string> wrong) {
        (string Tick, string Allows)[] rows = [
            ("HandsOk", "hands"), ("LeashOk", "leash"), ("CarryOk", "balloon carry tail"),
            ("LewdOk", "18+"), ("KissOk", "kiss"), ("UndressOk", "undress"),
            ("DpsOk", "18+ DPS stroke toy remote"), ("TouchOk", "touch")
        ];
        var h = Wire.Start();
        foreach(var (tick, allows) in rows) {
            foreach(var (name, _) in rows) if(name != "LewdOk") h["Def" + name] = name == tick;
            Expect(wrong, "default " + tick, Allowed(h), tick == "LewdOk" ? "" : allows);
        }
        // (everything on by default: a choice of their own takes its place)
        foreach(var (name, _) in rows) if(name != "LewdOk") h["Def" + name] = true;
        h["syncUid"] = "TESTASELF4";
        h.Put("autoPairUids", Uid);
        h.Put("syncPeers", Uid, Headless.New("PeerInfo", ("Ident", "here"), ("Online", true)));
        var auto = Headless.New("AutoPairPref", ("Ident", "here"), ("Uid", Uid), ("Own", 127));
        var pair = Headless.New("SyncPair", ("Uid", Uid));
        h["AutoPairPrefs"] = new[] { auto };
        foreach(var who in new[] { auto, pair }) {
            if(who == pair) h["SyncPairs"] = new[] { pair };
            foreach(var (tick, allows) in rows) {
                foreach(var (name, _) in rows) Headless.Set(who, name, tick == name);
                Expect(wrong, who.GetType().Name + " " + tick, Allowed(h), allows);
            }
        }
        foreach(var (name, _) in rows) Headless.Set(pair, name, true);
        var cold = Headless.Field(Headless.Kind("PassedOut")!, "cold")!;
        var awake = cold.GetValue(null);
        try {
            cold.SetValue(null, Headless.New("PassedOut+Cold", ("shown", new HashSet<nint>()), ("me", true)));
            foreach(var method in new[] { "KissAccepted", "UndressWhitelisted", "DpsAccepted", "RemoteToyAccepted" })
                Expect(wrong, method + " while out", h.Call(method, Uid), false);
            foreach(var method in new[] { "DpsOkFrom", "ToyOkFrom" })
                Expect(wrong, method + " while out", h.Call(method, Pair(h)), false);
        } finally { cold.SetValue(null, awake); }
        foreach(var kind in new[] { "TailDrag", "Kiss", "Toy", "RemoteToy" }) Answer(h, kind, "Deny");
        h.Put("leashSlipped", Uid, DateTime.UtcNow.AddHours(1));
        Expect(wrong, "just refused or slipped, even ticked", Allowed(h), "hands 18+ undress touch");
    }

    private static void Answer(Headless h, string kind, string choice) =>
        h.Call("RecordConsent", Enum.Parse(Headless.Kind("ConsentKind")!, kind), Enum.Parse(Headless.Kind("ConsentChoice")!, choice), Uid, "here");

    private static void Always(List<string> wrong) {
        var h = Wire.Start();
        h["syncUid"] = "TESTASELF4";
        h.Put("autoPairUids", Uid);
        h.Put("syncPeers", Uid, Headless.New("PeerInfo", ("Ident", "here"), ("Online", true)));
        foreach(var (kind, tick, bit) in new (string, string, int)[] {
            ("Hands", "HandsOk", 1), ("Leash", "LeashOk", 2), ("Balloon", "CarryOk", 4), ("Carry", "CarryOk", 4),
            ("TailDrag", "CarryOk", 4), ("Kiss", "KissOk", 8), ("Undress", "UndressOk", 16), ("Lewd", "LewdOk", 0),
            ("Dps", "DpsOk", 32), ("Toy", "DpsOk", 32), ("RemoteToy", "DpsOk", 32)
        }) {
            var auto = Headless.New("AutoPairPref", ("Ident", "here"), ("Uid", Uid), ("Own", 0));
            h["AutoPairPrefs"] = new[] { auto };
            h["SyncPairs"] = Array.Empty<object>();
            Answer(h, kind, "Always");
            Expect(wrong, kind + " auto pair", Headless.PairValue(auto, tick), true);
            Expect(wrong, kind + " kept apart from defaults", Headless.PairValue(auto, "Own"), bit);
            var pair = Headless.New("SyncPair", ("Uid", Uid));
            h["SyncPairs"] = new[] { pair };
            Answer(h, kind, "Always");
            Expect(wrong, kind + " direct pair", Headless.PairValue(pair, tick), true);
        }
    }

    private static void Hands(List<string> wrong) {
        var h = Wire.Start();
        h["syncUid"] = "TESTASELF4";
        h["holdHandsWith"] = Headless.PairValue(Pair(h), "Owner");
        foreach(var mine in new[] { "none", "ask", "yes" })
            foreach(var theirs in new[] { "none", "hq", "hk" }) {
                h["holdHandsDown"] = mine == "ask";
                h["DefHandsOk"] = mine == "yes";
                var word = theirs == "none" ? "" : $",\"{theirs}\":[\"TESTASELF4\"]";
                Wire.Hear(h, Uid, $"{{\"v\":1,\"h\":[]{word}}}");
                Expect(wrong, $"hands: mine {mine}, theirs {theirs}", h.Call("HandsAgreed", Pair(h)), mine != "none" && theirs != "none");
            }
    }

    private static void Once(List<string> wrong) {
        var h = Wire.Start();
        h["DefTouchOk"] = false;
        foreach(var (kind, once, allows) in new (string, string, string)[] {
            ("Hands", "handsOnce", "hands"), ("Leash", "leashOnce", "leash"), ("Balloon", "balloonOnce", "balloon"),
            ("Carry", "carryOnce", "balloon carry"), ("TailDrag", "tailDragOnce", "tail"), ("Lewd", "lewdOnce", "18+"),
            ("Toy", "toyOnce", "toy"), ("RemoteToy", "remoteToyOnce", "remote")
        }) {
            // (neither a pair nor an auto pair left to save Always on)
            foreach(var answer in new[] { "Once", "Always" }) {
                Answer(h, kind, answer);
                Expect(wrong, kind + " " + answer, Allowed(h), allows);
                h.Put(once);
            }
        }
        h.Put("leashOnce", Uid);
        h.Put("lewdOnce", Uid);
        Expect(wrong, "both yeses", Allowed(h), "leash leash18 18+");
        h.Call("SlipLeashes");
        Expect(wrong, "slipped", Allowed(h), "");
        Answer(h, "Kiss", "Once");
        Expect(wrong, "kiss once, Touch off", Allowed(h), "");
        h["DefTouchOk"] = true;
        Expect(wrong, "kiss once", Allowed(h), "kiss touch");
        h.Put("kissOnce", Uid, DateTime.UtcNow.AddMinutes(-1));
        Answer(h, "Dps", "Once");
        h.Put("dpsOnceFor", (object)new object[] { Uid, 0, false });
        Expect(wrong, "kiss over, one spot agreed", Allowed(h), "DPS touch");
        Expect(wrong, "another spot", h.Call("DpsAcceptedFor", Pair(h), 1, false), false);
        Expect(wrong, "the other way round", h.Call("DpsAcceptedFor", Pair(h), 0, true), false);
        h.Put("dpsOnceFor", (object)new object[] { Uid, 3, true });
        Expect(wrong, "either hand", h.Call("DpsAcceptedFor", Pair(h), 4, true), true);
    }

    private static void Back(List<string> wrong) {
        var h = Wire.Start();
        var r = Pair(h);
        Headless.Set(r, "Ident", "here");
        var kept = (IDictionary)h.Get("onceKept")!;
        try {
            foreach(var after in new[] { "10 seconds", "21 seconds", "another zone", "slipped", "forgotten", "off", "logged out" }) {
                h["Enabled"] = after != "off";
                Headless.Answer("IClientState.IsLoggedIn", _ => after != "logged out");
                h.Put("handsOnce", Uid);
                h.Call("KeepOnce", Uid, r);
                h.Put("handsOnce");
                if(kept[Uid] is { } saved) {
                    Headless.Set(saved, "At", ((Stopwatch)h.Get("clock")!).Elapsed.TotalSeconds - (after == "21 seconds" ? 21 : 10));
                    if(after == "another zone") Headless.Set(saved, "Place", (ushort)1);
                }
                if(after == "slipped") h.Call("SlipLeashes");
                if(after == "forgotten") h.Call("ConsentsForget");
                h["Enabled"] = true;
                h.Call("OnceAgain", Uid, r);
                Expect(wrong, "back after " + after, h.Call("IAcceptHands", Uid), after == "10 seconds");
            }
        } finally { StandIn.Answers.TryRemove("IClientState.IsLoggedIn", out _); }
    }

    private static void Questions(List<string> wrong) {
        var h = Wire.Start();
        var line = (IList)h.Get("consentLine")!;
        var clock = (Stopwatch)h.Get("clock")!;
        bool Turn(string id, int token = 0) {
            object?[] args = [id, Uid, id, token, false];
            var shown = (bool)h.Call("ConsentTurn", args)!;
            Expect(wrong, id + " armed on arrival", args[4], false);
            return shown;
        }
        // (one frame, however long the checks themselves take)
        clock.Stop();
        try {
            string[] asking = ["hands", "leash", "fight", "carry", "undress", "kiss", "dpslive", "dps", "toy", "duo", "remotetoy", "anim"];
            foreach(var id in asking) Expect(wrong, id + " first", Turn(id), id == "hands");
            Expect(wrong, "another token", Turn("hands", 1), false);
            foreach(var next in "fight undress dpslive duo leash carry kiss dps toy remotetoy anim".Split(' ')) {
                Headless.Set(line[0]!, "Seen", clock.Elapsed.TotalSeconds - 1);
                Expect(wrong, "next up " + next, Turn(next), true);
            }
            Expect(wrong, "new question still waiting", Turn("hands", 1), false);
        } finally { clock.Start(); }
    }

    private static void Requests(List<string> wrong) {
        var h = Wire.Start();
        var me = (string)h.Call("MyIdent")!;
        var invite = $"{{\"v\":1,\"h\":[],\"fg\":{{\"i\":[1,\"{me}\"]}}}}";
        Wire.Hear(h, Uid, invite);
        Wire.Hear(h, Wire.OtherUid, invite);
        Expect(wrong, "first invite", h.Get("fightAsking"), Uid);
        var fight = Headless.PairValue(Pair(h, Wire.OtherUid), "Fight")!;
        Expect(wrong, "second invite waits", (double)Headless.PairValue(fight, "InvitedAt")! > 0, true);

        Answer(h, "Undress", "Once");
        Headless.Set(Pair(h), "UndressWanted", 4);
        Headless.Set(Pair(h), "UndressAskedAt", DateTime.UtcNow.AddMinutes(-1));
        h.Call("UpdateUndressConsent");
        Expect(wrong, "late answer spent", ((HashSet<string>)h.Get("undressOnce")!).Contains(Uid), false);

        var start = h.Ipc["GrabbySlappy.Dps.Live.Start"].Answers!;
        var asks = (IList)h.Get("dpsLiveAsks")!;
        Headless.Answer("IFramework.IsInFrameworkUpdateThread", _ => true);
        try {
            foreach(var spot in new[] { 0, 0, 1 }) start.DynamicInvoke(2, spot, true, true);
            Expect(wrong, "one live question per spot", asks.Count, 2);
            h.Put("dpsDenied", Uid, DateTime.UtcNow.AddMinutes(1));
            start.DynamicInvoke(2, 2, true, true);
            Expect(wrong, "no more after refusal", asks.Count, 2);
        } finally { StandIn.Answers.TryRemove("IFramework.IsInFrameworkUpdateThread", out _); }
    }
}
