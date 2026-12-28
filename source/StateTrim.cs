using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>Your state, still too long with all left out of it that a pair keeps as it was (StateOut.cs): what goes then, so that
/// your no and your letting go arrive whatever else is going on. Words are left out whole, none is changed or added (but for the lists of
/// people you refuse, if even they are too long): to every version a word that isn't there is "off", "none" or "no". No game in here
/// (tests/Contracts).</summary>
internal static class StateTrim {
    /// <summary>Never left out: your hands, what you refuse ("duo" too: the no to a pair emote is in it), letting go -
    /// and what's counted, or asked with a count: not there it's 0, and once it's back it would be done over again.</summary>
    private static readonly HashSet<string> Must = [
        "v", "h", "ses", "lg", "tx", "nh", "hn", "hx", "ln", "kyn", "cyn", "dpn", "dpt", "rtn", "animOn", "animNo", "rpk", "duo",
        "lc", "hswn", "yk", "ud", "cx", "cl", "cc", "rc", "fd", "hd", "kcr",
        // (what a yes doesn't go for: without it the yes would be to more. And being passed out, a no of its own)
        "dpw", "lx", "ntw", "nfl", "cyb", "cyc", "cyd", "udn", "rpo", "rph", "rpa",
        // (a game that's on, and what you do in it: left out, whoever's at yours would think you've gone)
        "ct", "cp", "cw", "ck", "bw", "bp", "plt", "pa", "rcw", "rcs", "rq",
    ];
    /// <summary>What you agree to: after all the rest (not there: not agreed, what's going on by it ends).</summary>
    private static readonly HashSet<string> Yes = ["hk", "ha", "lk", "kyk", "cyk", "dpk", "rtk", "tyk", "txo", "ntwo", "nflo"];
    /// <summary>Lists of people you refuse: if even they are too long, fewer of them - the last ones, mostly the newest.</summary>
    private static readonly HashSet<string> Refused = ["hn", "hx", "ln", "kyn", "cyn", "dpn", "dpt", "rtn", "animNo", "udn"];

    /// <summary>It with as few words left out as it takes, the longest first.</summary>
    /// <param name="most">Bytes it may have.</param>
    /// <param name="gone">Which were left out.</param>
    public static string Fit(string state, int most, List<string> gone) {
        List<(string Name, string Text)> words;
        try {
            using var d = JsonDocument.Parse(state);
            words = d.RootElement.EnumerateObject().Select(w => (w.Name, w.Value.GetRawText())).ToList();
        } catch(JsonException) { return state; }   // (nobody could read it)
        static int Size((string Name, string Text) w) => Encoding.UTF8.GetByteCount(w.Name) + Encoding.UTF8.GetByteCount(w.Text) + 4;   // (its quotes, colon and comma)
        var size = words.Sum(Size) + 1;
        void Drop(Func<string, bool> which) {
            foreach(var w in words.Where(w => which(w.Name)).OrderByDescending(Size).ToList()) {
                if(size <= most) return;
                words.Remove(w);
                size -= Size(w);
                gone.Add(w.Name);
            }
        }
        static bool MayGo(string name) => !Must.Contains(name) && !Yes.Contains(name);
        // (a shared animation: not there it's over for good, all the others come back by themselves. So it stays, if it's enough that they go)
        if(size - words.Where(w => MayGo(w.Name) && w.Name != "anim").Sum(Size) <= most) Drop(name => MayGo(name) && name != "anim");
        else Drop(MayGo);
        Drop(Yes.Contains);
        for(var people = 32; size > most && people >= 8; people /= 2) {
            for(var i = 0; i < words.Count; i++) if(Refused.Contains(words[i].Name)) words[i] = (words[i].Name, Last(words[i].Text, people));
            size = words.Sum(Size) + 1;
        }
        // (whose hands, thrown items and fluids you refuse is never fewer: still too long, it's everyone's)
        if(size > most) for(var i = 0; i < words.Count; i++) if(words[i].Name is "tx" or "ntw" or "nfl" && words[i].Text != "[]") words[i] = (words[i].Name, "[\"*\"]");
        return "{" + string.Join(',', words.Select(w => $"\"{w.Name}\":{w.Text}")) + "}";
    }

    private static string Last(string list, int count) {
        using var d = JsonDocument.Parse(list);
        return "[" + string.Join(',', d.RootElement.EnumerateArray().TakeLast(count).Select(one => one.GetRawText())) + "]";
    }
}
