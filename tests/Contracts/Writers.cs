using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GrabbySlappy.Tests;

/// <summary>Who writes your state (source/StateOut.cs): each heard in one of Wire's cases, every word decided on, and one that fails alone.</summary>
internal static class Writers {
    /// <summary>What a state too long for one message may be without (source/StateTrim.cs has the rest): not there, it's off, none or as it was. A new
    /// word belongs here or in one of the lists there.</summary>
    private const string MayGo =
        "anim animSent bf cg cgr cla cr cs csp cyr cys dg dgl dgr dgs dgy dp dpa dph dpm dps2 dsp dsq duoSent few fg fm fmd fmg fmlp fms " +
        "fmtg fmtl fmtp fmts fwt fx gc gt gtw hg hgi hnd ho hpa hpp hps hq hsg hsga hsgf hsl hso hsp hss hsw idf idfe idts jg jgd jgr jgs " +
        "kc kcp kcv kn ks l lkb lks ll lm lo lpo lq lsc lt me mk mn mo nl pb pd pdl ph phb phd phf phk phm phr phs pht phw phx phy phz pl " +
        "pm pp ps pst rk rpd rpp rps rpt rtg rtp rtr rts rw sg ssq stl tj tp tya tyb tyw ykt";
    /// <summary>Only the game has what they tell of (a wall to lean on, a worn piece, Customize+) - or another suite hears it (tests/Statuses, tests/Games).</summary>
    private static readonly string[] Unheard = ["leans", "stance", "cage", "soft spacing", "status", "games"];

    private static readonly HashSet<string> spoke = new();

    private static IEnumerable<string> Names(object of) => ((Array)Headless.Field(of.GetType(), "<parts>P")!.GetValue(of)!).Cast<object>().Select(p => (string)p.GetType().GetProperty("Name")!.GetValue(p)!);

    /// <summary>Whoever had something to say in what that one has just sent.</summary>
    public static void Heard(Headless h) {
        if(Headless.Field(Headless.PluginType, "stateOut") == null) return;   // (a build from before it)
        var said = (string[])Headless.Field(h.Its("stateOut").GetType(), "last")!.GetValue(h.Its("stateOut"))!;
        foreach(var (name, words) in Names(h.Its("stateOut")).Zip(said)) if(words.Length > 0) spoke.Add(name);
    }

    public static void Run(Action<string, IReadOnlyList<string>, string> check, IReadOnlyDictionary<string, string> said) {
        var wrong = new List<string>();
        var words = new HashSet<string>();
        foreach(var (name, state) in said.Where(s => !s.Key.StartsWith("message.") && s.Value.StartsWith('{'))) {
            using var d = JsonDocument.Parse(state);
            var all = d.RootElement.EnumerateObject().Select(w => w.Name).ToList();
            wrong.AddRange(all.GroupBy(w => w).Where(w => w.Count() > 1).Select(w => $"{name}: \"{w.Key}\" is said {w.Count()} times"));
            words.UnionWith(all);
        }
        check("no word is said twice in one state: the last would be read, the first lost", wrong, $"{words.Count} words");

        var h = Wire.Start();
        var names = Names(h.Its("stateOut")).ToList();
        wrong = names.GroupBy(n => n).Where(n => n.Count() > 1).Select(n => $"two are called {n.Key}").Concat(names.Except(spoke).Except(Unheard).Select(n => $"{n}: no case in Wire.cs has it say anything")).Concat(Unheard.Where(n => !names.Contains(n) || spoke.Contains(n)).Select(n => $"{n}: gone, or heard now - out of Unheard")).ToList();
        check("everyone who writes your state is heard in a case", wrong, $"{names.Count - Unheard.Length} of {names.Count}, the rest needs the game");

        var trim = Headless.Dll.GetType("GrabbySlappy.StateTrim")!;
        var stays = new[] { "Must", "Yes" }.SelectMany(list => (IEnumerable<string>)Headless.Field(trim, list)!.GetValue(null)!).ToHashSet();
        var goes = MayGo.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        wrong = words.Except(stays).Except(goes).Order().Select(w => $"\"{w}\": may a state be without it? Then in MayGo (Writers.cs), else in StateTrim's Must or Yes").Concat(goes.Intersect(stays).Select(w => $"\"{w}\" is in both")).ToList();
        check("every word's been decided on: what goes when it's too much", wrong, $"{goes.Count} may go");

        // ---- one that throws
        wrong = new();
        h.Put("carries|carrying.carries", Headless.New("CarryOne", ("To", "INVENTED"), ("Kind", 2), ("Slot", 1)));
        var first = Next(h);
        var carries = h.Get("carries|carrying.carries");
        var before = h.Errors.Count;
        (h["carries|carrying.carries"], h["HairOff"]) = (null, true);
        var second = Next(h);
        h["letGoCount|letGo.Count"] = 77;
        var third = Next(h);
        if(!first.ContainsKey("cys") || first.ContainsKey("nh")) wrong.Add("it isn't as it should be to begin with");
        if(second.GetValueOrDefault("cys") != first["cys"]) wrong.Add($"its words: {second.GetValueOrDefault("cys", "gone")}, not {first["cys"]}");
        if(second.GetValueOrDefault("nh") != "1" || third.GetValueOrDefault("lg") != "77") wrong.Add("what others say afterwards isn't there");
        if(h.Errors.Count - before != 1) wrong.Add($"said {h.Errors.Count - before} times");
        h["carries|carrying.carries"] = carries;
        h.Put("carries|carrying.carries");
        h["letGoCount|letGo.Count"] = 78;
        if(Next(h).ContainsKey("cys")) wrong.Add("right again, and still what it was");
        // (somebody else by now: nothing of the last one's)
        h.Put("carries|carrying.carries", Headless.New("CarryOne", ("To", "INVENTED"), ("Kind", 2), ("Slot", 1)));
        h["letGoCount|letGo.Count"] = 79;
        if(!Next(h).ContainsKey("cys")) wrong.Add("nothing carried again");
        h["carries|carrying.carries"] = null;
        h.Call("ResetSyncSession");
        if(h.Call("stateOut.Write", 0)!.ToString()!.Contains("INVENTED")) wrong.Add("another connection is told what the last one was");
        check("one that can't be put together stays as it last was, the rest goes on", wrong, "so it does");
    }

    /// <summary>What's sent now, word by word.</summary>
    private static Dictionary<string, string> Next(Headless h) {
        Headless.Set(h.Its("stateOut"), "sentAt", DateTime.MinValue);
        Headless.Set(h.Its("stateOut"), "lookedAt", 0L);
        var text = Wire.Sent(h);
        if(text.Length == 0) return [];
        using var d = JsonDocument.Parse(text);
        return d.RootElement.GetProperty("d").EnumerateObject().ToDictionary(w => w.Name, w => w.Value.GetRawText());
    }
}
