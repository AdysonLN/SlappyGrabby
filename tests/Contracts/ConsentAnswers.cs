using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.Types;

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
        Waiting(wrong);
        Once(wrong);
        StopAll(wrong);
        check("what each tick and each once lets a pair do", wrong, "only what was agreed");
        wrong = new();
        Permissions(wrong);
        Leashes(wrong);
        DpsSpot(wrong);
        DpsHands(wrong);
        Split(wrong);
        check("taking back 18+, several leashes, one DPS spot, and thrown items and fluids apart from Touch", wrong, "only what is still agreed");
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
        if(For("KissAccepted")) yes.Add("kiss");
        if(For("UndressWhitelisted")) yes.Add("undress");
        if((bool)h.Call("DpsAcceptedFor", r, 0, false)!) yes.Add("DPS");
        if((bool)h.Call("DpsOkFrom", r)!) yes.Add("stroke");
        if((bool)h.Call("ToyOkFrom", r)!) yes.Add("toy");
        if(For("RemoteToyAccepted")) yes.Add("remote");
        if(For("PairTouchAllowed")) yes.Add("touch");
        if(For("PairThrowsAllowed")) yes.Add("throws");
        if(For("PairFluidsAllowed")) yes.Add("fluids");
        return string.Join(' ', yes);
    }

    private static void Ticks(List<string> wrong) {
        (string Tick, string Allows)[] rows = [
            ("HandsOk", "hands"), ("LeashOk", "leash"), ("CarryOk", "balloon carry tail"),
            ("LewdOk", "18+"), ("KissOk", "kiss"), ("UndressOk", "undress"),
            ("DpsOk", "18+ DPS stroke toy remote"), ("TouchOk", "touch"),
            ("ThrowOk", "throws"), ("FluidsOk", "fluids")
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
        var auto = Headless.New("AutoPairPref", ("Ident", "here"), ("Uid", Uid), ("Own", 511));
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
        Expect(wrong, "just refused or slipped, even ticked", Allowed(h), "hands 18+ undress touch throws fluids");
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
        h["holdHandsWith|holdHandsKey.holdHandsWith"] = Headless.PairValue(Pair(h), "Owner");
        foreach(var mine in new[] { "none", "ask", "yes" })
            foreach(var theirs in new[] { "none", "hq", "hk" }) {
                h["holdHandsDown|holdHandsKey.holdHandsDown"] = mine == "ask";
                h["DefHandsOk"] = mine == "yes";
                var word = theirs == "none" ? "" : $",\"{theirs}\":[\"TESTASELF4\"]";
                Wire.Hear(h, Uid, $"{{\"v\":1,\"h\":[]{word}}}");
                Expect(wrong, $"hands: mine {mine}, theirs {theirs}", h.Call("HandsAgreed", Pair(h)), mine != "none" && theirs != "none");
            }
    }

    /// <summary>A hand on a hand is held and said, but not shown before both have agreed: on whoever's screen.</summary>
    private static void Waiting(List<string> wrong) {
        var h = Wire.Start();
        h["syncUid"] = "TESTASELF4";
        var (pal, other, mine) = ((nint)Headless.PairValue(Pair(h), "Owner")!, (nint)Headless.PairValue(Pair(h, Wire.OtherUid), "Owner")!, Headless.MyIdent());
        var me = ((IGameObject)h.Call("SelfActor")!).Address;
        var hand = Wire.Zone("Hand");
        object Hold(nint on, float weight = 0) => Headless.New("HandHold", ("Side", 0), ("Actor", on), ("Zone", hand), ("Weight", weight));
        bool Away(object hold) => (bool)hold.GetType().GetProperty("Away", Headless.Any)!.GetValue(hold)!;

        // (yours on theirs)
        var yours = Hold(pal);
        h.Put(Headless.OwnHands, yours, null);
        void Own(string what, string state, bool waits) {
            Wire.Hear(h, Uid, "{\"v\":1,\"h\":[]" + state + "}");
            h.Call("handAsking.WaitForYes");
            Expect(wrong, "your hand on theirs, " + what, Away(yours), waits);
        }
        Own("asked", "", true);
        Expect(wrong, "it's said all the same", Wire.Sent(h).Contains($"\"z\":{hand}"), true);
        Own("agreed", ",\"hk\":[\"TESTASELF4\"]", false);
        Own("taken back", "", true);
        Own("their key on you", ",\"hq\":[\"TESTASELF4\"]", false);
        // (nothing heard yet: a new one isn't shown, one that's shown stays)
        Headless.Set(Pair(h), "HeardConsent", false);
        h.Call("handAsking.WaitForYes");
        Expect(wrong, "their first state still to come, a new hand", Away(yours), true);
        h.Put(Headless.OwnHands, yours = Hold(pal, 1), null);
        h.Call("handAsking.WaitForYes");
        Expect(wrong, "their first state still to come, hands joined", Away(yours), false);

        // (theirs on yours, and one pair's on another's)
        const string Third = "TESTAPAL33";   // (a code that could be one: the other's isn't)
        h.Put(Headless.OwnHands, null, null);
        Wire.Hear(h, Third, """{"v":1,"h":[]}""");
        h["SyncPairs"] = new[] { Headless.New("SyncPair", ("Uid", Uid)), Headless.New("SyncPair", ("Uid", Third)) };
        h.Put("syncPeers", Uid, Headless.New("PeerInfo", ("Ident", "pal"), ("Online", true)), Third, Headless.New("PeerInfo", ("Ident", "other"), ("Online", true)));
        h.Call("remoteStates.Drop|DropRemote", Wire.OtherUid);
        var others = (string)h.Call("IdentOf", other)!;
        h.Put("byIdent", "pal", pal, "other", other, mine, me, others, other);
        // (heard from a nobody at address 0: they'd be taken for somebody else than the last frame's, and start anew)
        void Hears(string uid, string state) {
            Headless.Set(Pair(h, uid), "BoundActor", (nint)0);
            Wire.Hear(h, uid, state);
            Headless.Set(Pair(h, uid), "Owner", uid == Uid ? pal : other);
        }
        void Theirs(string what, nint on, string to, bool waits) {
            Hears(Uid, $"{{\"v\":1,\"h\":[{{\"s\":0,\"z\":{hand},\"to\":\"{to}\"}}]}}");
            var hold = Hold(on);
            Headless.HandItems(Pair(h)).SetValue(hold, 0);
            h.Call("remoteHands.Update|UpdateRemotes");
            Expect(wrong, "their hand on " + what + ", still held", Headless.HandValue(hold, "Releasing"), false);
            Expect(wrong, "their hand on " + what, Away(hold), waits);
        }
        h["DefHandsOk"] = false;
        Theirs("yours, asked", me, mine, true);
        h.Put("handsOnce", Uid);
        Theirs("yours, agreed", me, mine, false);
        Hears(Third, """{"v":1,"h":[]}""");
        Theirs("another pair's, asked", other, others, true);
        Hears(Third, $$"""{"v":1,"h":[],"hk":["{{Uid}}"]}""");
        Theirs("another pair's, agreed", other, others, false);
        // (no pair of yours any more: as the one who holds says)
        h.Call("remoteStates.Drop|DropRemote", Third);
        Theirs("a stranger's", other, others, false);
        Theirs("a stranger's, said to wait", other, others + "\",\"wt\":1,\"x\":\"", true);

        // (yours, and they're gone before they've answered: it doesn't come up now)
        Hears(Uid, """{"v":1,"h":[]}""");
        h.Put(Headless.OwnHands, yours = Hold(pal), null);
        h.Call("handAsking.WaitForYes");
        Expect(wrong, "asked again", Away(yours), true);
        h.Call("remoteStates.Drop|DropRemote", Uid);
        h.Call("handAsking.WaitForYes");
        Expect(wrong, "gone before they've answered", Away(yours), true);
    }

    private static void Once(List<string> wrong) {
        var h = Wire.Start();
        (h["DefTouchOk"], h["DefThrowOk"], h["DefFluidsOk"]) = (false, false, false);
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
        Answer(h, "Lewd", "Once");   // (asked about carrying upside down)
        Answer(h, "Leash", "Once");
        Expect(wrong, "plain leash and 18+ carry", Allowed(h), "leash 18+");
        Headless.Set(Pair(h), "WantedLeashes", new[] { Headless.New("WantedLeash", ("To", "me"), ("Crotch", true)) });
        Expect(wrong, "18+ leash still asks", h.Call("LeashNeedsAnswer", Pair(h), "me", DateTime.UtcNow), true);
        h.Put("lewdOnce");
        Answer(h, "Leash18", "Once");
        Expect(wrong, "18+ leash only", Allowed(h), "leash leash18");
        h.Call("SlipLeashes");
        Expect(wrong, "slipped", Allowed(h), "");
        Answer(h, "Kiss", "Once");
        Expect(wrong, "kiss once, Touch off", Allowed(h), "kiss");
        h["DefTouchOk"] = true;
        Expect(wrong, "kiss once", Allowed(h), "kiss touch");
        h.Put("kissOnce", Uid, DateTime.UtcNow.AddMinutes(-1));
        Answer(h, "Dps", "Once");
        h.Put("dpsOnceFor", (object)new object[] { Uid, 0, false });
        Expect(wrong, "kiss over, one spot agreed", Allowed(h), "DPS touch");
        Expect(wrong, "another spot", h.Call("DpsAcceptedFor", Pair(h), 1, false), false);
        Expect(wrong, "the other way round", h.Call("DpsAcceptedFor", Pair(h), 0, true), false);
    }

    private static void StopAll(List<string> wrong) {
        var h = Wire.Start();
        h["DefTouchOk"] = true;
        h["SyncPairs"] = new[] { Headless.New("SyncPair", ("Uid", Wire.OtherUid), ("HandsOk", true)) };
        h.Call("DenyConsent", Enum.Parse(Headless.Kind("ConsentKind")!, "Lewd"), Wire.OtherUid);
        h.Call("animationSync.AnimDeny", Pair(h), 1);
        foreach(var kind in new[] { "Hands", "Leash18", "Balloon", "Carry", "TailDrag", "Lewd", "Kiss", "Undress", "Toy", "RemoteToy" })
            Answer(h, kind, "Once");
        var once = Enum.Parse(Headless.Kind("ConsentChoice")!, "Once");
        h.Call("RecordDpsConsent", Pair(h), once, "here", 0, false);
        Expect(wrong, "before Stop All", Allowed(h), "hands leash leash18 balloon carry tail 18+ kiss DPS toy remote touch throws fluids");
        Expect(wrong, "undress still unused", h.Call("UndressAgreed", Uid, false), true);
        var toast = Headless.New("ConsentToast", ("player", Pair(h, Wire.OtherUid)), ("name", "here"), ("message", "ask"));
        Headless.Set(toast, "choice", once);
        h.Put("consentToasts", "kiss", toast);

        h.Call(Headless.StopAll, "test");
        Expect(wrong, "after Stop All", Allowed(h), "touch throws fluids");
        Expect(wrong, "undress spent", h.Call("UndressAgreed", Uid, true), false);
        Expect(wrong, "once awaiting the next frame", ((IDictionary)h.Get("consentToasts")!).Contains("kiss"), false);
        Expect(wrong, "saved tick", h.Call("IAcceptHands", Wire.OtherUid), true);
        Expect(wrong, "refusal", h.Call("LewdToldNo", Wire.OtherUid), true);
        Expect(wrong, "mute", ((IDictionary)h.Get("animationSync.animMuted")!).Contains(Uid), true);
        h.Call("RecordDpsConsent", Pair(h), once, "here", 1, false);
        Expect(wrong, "new DPS leaves the old spot off", h.Call("DpsAcceptedFor", Pair(h), 0, false), false);
    }

    private static void Permissions(List<string> wrong) {
        foreach(var direct in new[] { true, false }) {
            var h = Wire.Start();
            h["syncUid"] = "TESTASELF4";
            h.Put("autoPairUids", Uid);
            h.Put("syncPeers", Uid, Headless.New("PeerInfo", ("Ident", "here"), ("Online", true)));
            var kind = direct ? "SyncPair" : "AutoPairPref";
            var saved = Headless.New(kind, ("Uid", Uid), ("CarryOk", true), ("LeashOk", true));
            if(!direct) {
                Headless.Set(saved, "Ident", "here");
                Headless.Set(saved, "Own", 127);
            }
            h[direct ? "SyncPairs" : "AutoPairPrefs"] = new[] { saved };
            var target = Headless.New("PairTarget", ("Uid", Uid), ("Ident", "here"), ("Name", "here"), ("Direct", direct));
            var pair = direct ? saved : null;
            object Read() => h.Call("ReadChoices", pair, direct ? null : saved)!;
            if(Headless.Field(Read().GetType(), "Lewd") == null) {
                wrong.Add("no 18+ tick in the permissions window");
                return;
            }
            Expect(wrong, kind + " at first", Headless.PairValue(Read(), "Lewd"), false);
            var me = Headless.MyIdent();
            Wire.Hear(h, Uid, $$"""{"v":1,"h":[],"cys":[["{{me}}",14,0]],"ll":[{"to":"{{me}}","cr":1}]}""");
            if(!direct) Answer(h, "Lewd", "Once");   // (taking it back ends an earlier once too)
            foreach(var on in new[] { true, false }) {
                var draft = Read();
                Headless.Set(draft, "Lewd", on);
                h.Call("ApplyChoices", target, pair, draft);
                Expect(wrong, kind + " saved", Headless.PairValue(saved, "LewdOk"), on);
                Expect(wrong, kind + " reopened", Headless.PairValue(Read(), "Lewd"), on);
                Expect(wrong, kind + " leash", h.Call("LeashAccepted", Pair(h), me), on);
                var carry = (string)h.Call("carrying.CarryState")!;
                Expect(wrong, kind + " ordinary carry", carry.Contains("\"cyk\""), true);
                Expect(wrong, kind + " upside down refused", carry.Contains("\"cyb\""), !on);
            }
            Answer(h, "Leash18", "Always");
            var off = Read();
            Headless.Set(off, "Leash", false);
            Headless.Set(off, "Carry", false);
            h.Call("ApplyChoices", target, pair, off);
            Expect(wrong, kind + " 18+ stays ticked on its own", Headless.PairValue(Read(), "Lewd"), true);
            Expect(wrong, kind + " still needs a leash yes", h.Call("LeashAccepted", Pair(h), me), false);
            Answer(h, "Leash", "Once");
            Expect(wrong, kind + " leash with the 18+ tick", h.Call("LeashAccepted", Pair(h), me), true);
            Headless.Set(off, "Lewd", false);
            h.Call("ApplyChoices", target, pair, off);
            Expect(wrong, kind + " plain once after unticking 18+", h.Call("LeashNeedsAnswer", Pair(h), me, DateTime.UtcNow), true);
        }
    }

    private static void Leashes(List<string> wrong) {
        var h = Wire.Start();
        Wire.MixedLeashes(h);
        var lines = (IList)Headless.PairValue(Pair(h), "WantedLeashes")!;
        var state = h.Call("stateOut.Write", 0)!.ToString()!;
        using var reply = JsonDocument.Parse(state);
        Expect(wrong, "holder", reply.RootElement.GetProperty("lk").GetRawText(), $"[\"{Uid}\"]");
        Expect(wrong, "except", reply.RootElement.TryGetProperty("lx", out var lx) ? lx.GetRawText() : "", $"[[\"{Uid}\",0,1],[\"{Uid}\",1,0]]");

        var holder = Wire.Start();
        holder["syncUid"] = Uid;
        var actor = (nint)Headless.PairValue(Pair(holder, Wire.OtherUid), "Owner")!;
        holder.Put("leashLines|leashes.leashLines", Headless.New("LeashLine", ("Actor", actor), ("Side", 0), ("Slot", 0)),
            Headless.New("LeashLine", ("Actor", actor), ("Side", 0), ("Slot", 1), ("Crotch", true)),
            Headless.New("LeashLine", ("Actor", actor), ("Side", 1), ("Slot", 0), ("Balloon", true)));
        Wire.Hear(holder, Wire.OtherUid, state);
        var mine = (IList)holder.Get("leashLines|leashes.leashLines")!;
        object? Visible(int i) => holder.Call("LeashVisible|LeashAcceptedBy", mine[i]);
        using var sent = JsonDocument.Parse(holder.Call("stateOut.Write", 0)!.ToString()!);
        for(var i = 0; i < 3; i++) {
            var line = sent.RootElement.GetProperty("ll")[i];
            Expect(wrong, "holder tells others " + i, line.TryGetProperty("ok", out var ok) && ok.GetInt32() == 1, i == 0);
            Expect(wrong, "paired with both " + i, holder.Call("LeashTakenBy", actor, lines[i], Uid), i == 0);
            Expect(wrong, "holder sees " + i, Visible(i), i == 0);
        }
        holder.Call("remoteStates.Drop|DropRemote", Wire.OtherUid);
        for(var i = 0; i < 3; i++)
            Expect(wrong, "holder sees through sync gap " + i, Visible(i), i == 0);
        Expect(wrong, "drawing alone gives no consent", holder.Call("LeashAcceptedBy", mine[0]), false);
        Headless.Set(mine[0]!, "Crotch", true);
        Expect(wrong, "changed clip during sync gap", Visible(0), false);
        Headless.Set(mine[0]!, "Crotch", false);
        Wire.Hear(holder, Wire.OtherUid, """{"v":1,"h":[]}""");
        Headless.Set(Pair(holder, Wire.OtherUid), "Owner", actor);
        Expect(wrong, "back without a yes", Visible(0), false);
        Wire.Hear(holder, Wire.OtherUid, $$"""{"v":1,"h":[],"lk":["{{Uid}}"]}""");
        Expect(wrong, "lk alone again", holder.Call("LeashTakenBy", actor, lines[1], Uid), true);

        var refusal = $$"""{"v":1,"h":[],"lk":["{{Uid}}"],"ln":["{{Uid}}"]}""";
        var plain = mine[0]!;
        Wire.Hear(holder, Wire.OtherUid, refusal);
        Expect(wrong, "0.1.1933 refusal takes all off", mine.Count, 0);
        holder.Put("leashLines|leashes.leashLines", plain);
        holder.Call("UpdateLeashConsent");
        Expect(wrong, "still refused next frame", mine.Count, 0);
        Wire.Hear(holder, Wire.OtherUid, """{"v":1,"h":[]}""");
        holder.Put("leashLines|leashes.leashLines", plain, Headless.New("LeashLine", ("Actor", actor), ("Slot", 1), ("Crotch", true)));
        Wire.Hear(holder, Wire.OtherUid, $$"""{"v":1,"h":[],"lk":["{{Uid}}"],"ln":["{{Uid}}"],"lx":[["{{Uid}}",0,1]]}""");
        Expect(wrong, "only the refused line comes off", mine.Count == 1 && mine[0] == plain, true);
        Wire.Hear(holder, Wire.OtherUid, refusal);   // (the refused line has gone, so lx has gone too)
        holder.Call("UpdateLeashConsent");
        Expect(wrong, "same refusal leaves the agreed line on", mine.Count == 1 && mine[0] == plain, true);
    }

    private static void DpsSpot(List<string> wrong) {
        var h = Wire.Start();
        (h["DefTouchOk"], h["DefThrowOk"], h["DefFluidsOk"]) = (false, false, false);
        var me = ((IGameObject)h.Call("SelfActor")!).Address;
        var pal = (nint)Headless.PairValue(Pair(h), "Owner")!;
        h.Call("RecordDpsConsent", Pair(h), Enum.Parse(Headless.Kind("ConsentChoice")!, "Once"), "here", 0, false);
        h.Going("Dps", "dpsNow", [new object[] { pal, me, 0, Headless.New("DpsHole") }]);
        Expect(wrong, "one spot in use", Allowed(h), "DPS");
        Answer(h, "Toy", "Once");
        Expect(wrong, "toy agreed separately", Allowed(h), "DPS toy");

        var other = Pair(h, Wire.OtherUid);
        var who = (string)h.Call("IdentOf", pal)!;
        var target = (nint)Headless.PairValue(other, "Owner")!;
        Wire.Hear(h, Wire.OtherUid, $$"""{"v":1,"h":[],"dpk":["{{who}}"]}""");
        Expect(wrong, "another pair agreed to DPS", h.Call("toybox.ToyTargetAllowed", Pair(h), target), false);
        Wire.Hear(h, Wire.OtherUid, $$"""{"v":1,"h":[],"tyk":["{{who}}"]}""");
        Expect(wrong, "another pair agreed to toys", h.Call("toybox.ToyTargetAllowed", Pair(h), target), true);
    }

    private static void DpsHands(List<string> wrong) {
        var h = Wire.Start();
        var remote = Pair(h);
        var pal = (nint)Headless.PairValue(remote, "Owner")!;
        var me = ((IGameObject)h.Call("SelfActor")!).Address;
        var zone = Wire.Zone("Penis");
        h["syncUid"] = "TESTASELF4";
        h["SyncPairs"] = new[] { Headless.New("SyncPair", ("Uid", Uid), ("TouchOk", true)) };
        h.Put("syncPeers", Uid, Headless.New("PeerInfo", ("Ident", "pal"), ("Online", true)));
        h.Put("byIdent", "pal", pal, "me", me);
        Wire.Hear(h, Uid, $$"""{"v":1,"h":[{"s":0,"z":{{zone}},"to":"me","st":1},{"s":1,"z":{{zone}},"to":"me","st":1}]}""");

        // (already in place: no skeleton needed to see which hand has to let go)
        var hands = Headless.HandItems(remote);
        void Check(string what, int kept, params object[] links) {
            h.Going("Dps", "dpsNow", links);
            for(var side = 0; side < 2; side++)
                hands.SetValue(Headless.New("HandHold", ("Side", side), ("Actor", me), ("Zone", zone)), side);
            h.Call("remoteHands.Update|UpdateRemotes");
            for(var side = 0; side < 2; side++)
                Expect(wrong, $"{what}, hand {side} released", Headless.HandValue(hands.GetValue(side)!, "Releasing"), side != kept);
        }
        var hole = Headless.New("DpsHole");
        Check("started here", 0, [new object[] { me, pal, 3, hole }]);
        h.Call("RecordDpsConsent", remote, Enum.Parse(Headless.Kind("ConsentChoice")!, "Once"), "here", 4, true);
        Expect(wrong, "the hand agreed to", h.Call("DpsAcceptedFor", remote, 4, true), true);
        Expect(wrong, "the other hand", h.Call("DpsAcceptedFor", remote, 3, true), false);
        Check("accepted once", 1, [new object[] { me, pal, 4, hole }]);
        Expect(wrong, "no general permission", h.Call("DpsOkFrom", remote), false);
        Check("ended", -1);
        Check("another spot", -1, [new object[] { me, pal, 5, hole }]);
        Check("same hand behind", -1, [new object[] { me, pal, 4, hole, true }]);
        Check("the other way round", -1, [new object[] { pal, me, 4, hole }]);
        Answer(h, "Dps", "Deny");
        Check("refused", -1, [new object[] { me, pal, 4, hole }]);
    }

    /// <summary>Touch, thrown items and fluids: each its own answer, and from or to a version that has only Touch, all three as that.</summary>
    private static void Split(List<string> wrong) {
        var h = Wire.Start();
        var (me, mine) = (((IGameObject)h.Call("SelfActor")!).Address, Headless.MyIdent());
        var pal = (nint)Headless.PairValue(Pair(h), "Owner")!;
        string Refused() => string.Join(' ', new[] { "TouchRefused", "ThrowsRefused", "FluidsRefused" }.Where(m => (bool)h.Call(m, pal)!).Select(m => m[..^7]));
        // (what's said for each three answers, and how it's taken by whoever hears it)
        foreach(var touch in new[] { true, false })
            foreach(var throws in new[] { true, false })
                foreach(var fluids in new[] { true, false }) {
                    (h["DefTouchOk"], h["DefThrowOk"], h["DefFluidsOk"]) = (touch, throws, fluids);
                    var said = (string)h.Call("TouchState")!;
                    var what = $"touch {touch}, throws {throws}, fluids {fluids}";
                    Expect(wrong, what + ": tx", said.Contains("\"tx\""), !touch);
                    Expect(wrong, what + ": ntw", said.Contains("\"ntw\""), throws != touch);
                    Expect(wrong, what + ": nfl", said.Contains("\"nfl\""), fluids != touch);
                    Wire.Hear(h, Uid, "{\"v\":1,\"h\":[]" + said.Replace((string)h.Call("IdentOf", pal)!, mine) + "}");
                    Expect(wrong, what + ": heard", Refused(), string.Join(' ', new[] { touch ? "" : "Touch", throws ? "" : "Throws", fluids ? "" : "Fluids" }.Where(w => w.Length > 0)));
                    h["shotRefusedAt"] = -1.0;
                    h.Call("UpdateShotRefused");
                    var shots = h.Get("shotRefused")!;
                    bool Lands(nint from, nint on) => !(bool)shots.GetType().GetMethod("Contains", [typeof((nint, nint))])!.Invoke(shots, [(from, on)])!;
                    Expect(wrong, what + ": theirs on you", Lands(pal, me), fluids);
                    Expect(wrong, what + ": yours on them", Lands(me, pal), fluids);
                }
        Wire.Hear(h, Uid, $$"""{"v":1,"h":[],"tx":["*"],"txo":["somebody"]}""");
        Expect(wrong, "an older version's everybody", Refused(), "Touch Throws Fluids");
        Wire.Hear(h, Uid, $$"""{"v":1,"h":[],"tx":["*"],"ntw":[],"nfl":["*"],"nflo":["{{mine}}"]}""");
        Expect(wrong, "everybody but you", Refused(), "Touch");

        // (saved by one that had only Touch, then Touch changed)
        foreach(var had in new[] { true, false }) {
            h = Wire.Start();
            var pair = Headless.New("SyncPair", ("Uid", Uid), ("TouchOk", had));
            object own = Headless.New("AutoPairPref", ("Ident", "one"), ("Own", 64), ("TouchOk", had)), follows = Headless.New("AutoPairPref", ("Ident", "two"), ("Own", 0), ("TouchOk", !had));
            (h["DefTouchOk"], h["DefThrowOk"], h["DefFluidsOk"]) = (!had, null, null);
            (h["SyncPairs"], h["AutoPairPrefs"]) = (new[] { pair }, new[] { own, follows });
            h.Call("AutoPrefsFollow");
            h["DefTouchOk"] = had;
            Headless.Set(pair, "TouchOk", !had);
            Headless.Set(own, "TouchOk", !had);
            h.Call("AutoPrefsFollow");
            foreach(var field in new[] { "ThrowOk", "FluidsOk" }) {
                Expect(wrong, $"{field} as Touch was: {had}, a pair", Headless.PairValue(pair, field), had);
                Expect(wrong, $"{field} as Touch was: {had}, an auto pair's own", Headless.PairValue(own, field), had);
                Expect(wrong, $"{field} as everybody's: {!had}", Headless.PairValue(follows, field), !had);
                Expect(wrong, $"{field} everybody's: {!had}", Headless.PairValue(h.Settings, "Def" + field), !had);
            }
        }
    }

    private static void Back(List<string> wrong) {
        var h = Wire.Start();
        var r = Pair(h);
        Headless.Set(r, "Ident", "here");
        Headless.Set(r, "WantedLeashes", new[] { Headless.New("WantedLeash", ("To", "me"), ("Crotch", true)) });
        var kept = (IDictionary)h.Get("onceKept")!;
        try {
            foreach(var after in new[] { "10 seconds", "21 seconds", "another zone", "slipped", "forgotten", "off", "logged out" }) {
                h["Enabled"] = after != "off";
                Headless.Answer("IClientState.IsLoggedIn", _ => after != "logged out");
                h.Put("handsOnce", Uid);
                Answer(h, "Leash18", "Once");
                h.Call("DropConsent", Uid, r);
                if(kept[Uid] is { } saved) {
                    Headless.Set(saved, "At", ((Stopwatch)h.Get("clock")!).Elapsed.TotalSeconds - (after == "21 seconds" ? 21 : 10));
                    if(after == "another zone") Headless.Set(saved, "Place", (ushort)1);
                }
                if(after == "slipped") h.Call("SlipLeashes");
                if(after == "forgotten") h.Call("ConsentsForget");
                h["Enabled"] = true;
                h.Call("OnceAgain", Uid, r);
                Expect(wrong, "back after " + after, h.Call("IAcceptHands", Uid), after == "10 seconds");
                Expect(wrong, "18+ leash after " + after, h.Call("LeashAccepted", r, "me"), after == "10 seconds");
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
        var me = Headless.MyIdent();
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
