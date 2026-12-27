using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>What's asked to be heard (source/Sounds.cs): which kinds are on, how loud the leash is, whose DPS, whose pair.</summary>
internal static class SoundCases {
    /// <summary>One of its methods by its name, what isn't given as it is by default.</summary>
    internal static object? Ask(this Headless h, string of, string method, params object?[] given) {
        var on = h.Get(of)!;
        var its = on.GetType().GetMethod(method, Headless.Any)!;
        try { return its.Invoke(on, its.GetParameters().Select((p, i) => i < given.Length ? given[i] : p.ParameterType == typeof(nint) ? (nint)0 : p.DefaultValue).ToArray()); }
        catch(TargetInvocationException ex) { throw new InvalidOperationException($"{method}: {ex.InnerException}", ex.InnerException); }
    }

    private static ICollection Kept(Headless h, string of, string field) => (ICollection)Headless.Field(h.Get(of)!.GetType(), field)!.GetValue(h.Get(of))!;

    private static void Run() {
        var me = Headless.Someone("Testa Probe", 0, new(100, 5, 80));
        var others = Enumerable.Range(1, 4).Select(i => Headless.Someone($"Proba {i}", i * 2, new(100 + i, 5, 80))).ToArray();
        Headless.Around([me, .. others]);
        var h = Headless.Start();
        int Asked(string name, bool dps = false) {
            h.Ask("soundPlayer", "Clear");
            h.Ask("soundPlayer", "Play", name, null, 1f, 0f, false, false, dps);
            return Kept(h, "soundPlayer", "asked").Count;
        }
        float Loud() => (float)Kept(h, "soundPlayer", "asked").Cast<System.Runtime.CompilerServices.ITuple>().Single()[2]!;

        // (its kind, by its name)
        var kinds = new (string Setting, string[] Names)[] {
            ("SoundSlaps", ["slap_1"]), ("SoundLeash", ["chain_taut_1", "clip_click", "plug_pop"]), ("SoundKiss", ["kiss_soft_1"]),
            ("RpSounds", ["rp_open_can"]), ("SoundDps", ["plap_hard_1", "moan_soft_2", "vibe_1"]),
        };
        foreach(var (setting, names) in kinds) {
            foreach(var (each, _) in kinds) h[each] = each != setting;
            var wrong = kinds.SelectMany(k => k.Names.Select(n => (k.Setting, Name: n))).Where(n => Asked(n.Name) != (n.Setting == setting ? 0 : 1)).Select(n => n.Name).ToList();
            Check($"{setting} off: only its own aren't played", wrong.Count == 0 && names.Length > 0, string.Join(", ", wrong));
        }
        Check("a shutter and a heartbeat: whatever is off", Asked("shutter") == 1 && Asked("heart_1") == 1);
        h["SoundDps"] = false; h["SoundKiss"] = true;
        Check("a lick, by a kiss's sound: goes by the DPS's", Asked("kiss_soft_1", true) == 0 && Asked("kiss_soft_1") == 1);
        h["SoundDps"] = true; h["SoundLeash"] = true; h["SoundLeashVolume"] = 0.5f; h["SoundChainMoving"] = true;
        Check("the leash as loud as it's set, the others not", Asked("chain_soft_1") == 1 && Loud() == 0.5f && Asked("slap_1") == 1 && Loud() == 1f);
        h["SoundChainMoving"] = false;
        Check("...its links while it swings: a switch of their own", Asked("chain_soft_1") == 0 && Asked("chain_taut_1") == 1);

        // (whose DPS: 1 is with you, 2 with 1, 3 with 4)
        bool Heard(nint who) => (bool)h.Ask("soundPlayer", "DpsHeard", who)!;
        object Link(int from, nint on) => new object[] { others[from - 1].Address, on, 0, Headless.New("DpsHole") };
        h.Going("Dps", "dpsNow", Link(3, others[3].Address), Link(2, others[0].Address), Link(1, me.Address));
        Check("other people's DPS on: everyone's heard", others.All(o => Heard(o.Address)));
        h["SoundDpsOthers"] = false;
        Check("...off: you, who's with you, and who's with them", Heard(me.Address) && Heard(others[0].Address) && Heard(others[1].Address) && !Heard(others[2].Address) && !Heard(others[3].Address));
        h.Ask("scene", "Over");
        Check("...nothing going on: you alone", Heard(me.Address) && !others.Any(o => Heard(o.Address)));

        // (whose pair)
        var remotes = (IDictionary)h.Get("remotes")!;
        string[] codes = ["PALDAREKT2", "PAUSEDPAL2", "AUTTPAERS2", "NEBEDYPAL2"];
        for(var i = 0; i < codes.Length; i++) remotes[codes[i]] = Headless.New("RemotePlayer", ("Uid", codes[i]), ("Owner", others[i].Address));
        h["Enabled"] = true; h["SyncEnabled"] = true; h["AutoPair"] = true; h["syncUid"] = "MYEWNCEDE2";
        h.Setting("SyncPairs", new object[] { Headless.New("SyncPair", ("Uid", codes[0])), Headless.New("SyncPair", ("Uid", codes[1]), ("Paused", true)) });
        h.Put("autoPairUids", codes[2]);
        string Sender(int i) => h.Call("SenderOf", others[i].Address)?.ToString() ?? "nobody's";
        Check("a direct pair's: by their code", Sender(0) == $"({codes[0]}, True)", Sender(0));
        Check("...one paused, or none any more: not to be heard", Sender(1) == "(, False)" && Sender(3) == "(, False)", $"{Sender(1)} {Sender(3)}");
        Check("...an auto pair whose character isn't known yet: neither", Sender(2) == "(, False)", Sender(2));
        ((IDictionary)h.Get("syncPeers")!)[codes[2]] = Headless.New("PeerInfo", ("Ident", "character"));
        Check("...known: by their character", Sender(2) == "(character, False)", Sender(2));
        Check("your own: nobody's", h.Call("SenderOf", me.Address) == null);

        // (a frame: what was asked for is gone through, by who may be heard)
        h.Ask("soundPlayer", "Clear");
        foreach(var o in others) h.Ask("soundPlayer", "Play", "slap_1", null, 1f, 0f, false, false, false, null, o.Address);
        h.Ask("soundPlayer", "PlayClip", new float[8], null, 1f, 5f, false, others[0].Address);
        h.Ask("soundPlayer", "Tick");
        Check("a frame: all of it begun, a channel for each pair who's heard", Kept(h, "soundPlayer", "asked").Count == 0 && Kept(h, "soundPlayer", "askedClips").Count == 0 && Kept(h, "pairSounds", "channels").Count == 2,
            $"{Kept(h, "soundPlayer", "asked").Count} {Kept(h, "soundPlayer", "askedClips").Count} {Kept(h, "pairSounds", "channels").Count}");
        h.Ask("soundPlayer", "Play", "slap_1");
        h.Ask("soundPlayer", "PlayClip", new float[8], null, 1f, 5f, false, (nint)0);
        h.Call("endings.OnLogout", 0, 0);
        Check("logged out: nothing asked for stays, and no channel", Kept(h, "soundPlayer", "asked").Count == 0 && Kept(h, "soundPlayer", "askedClips").Count == 0 && Kept(h, "pairSounds", "channels").Count == 0);
    }
}
