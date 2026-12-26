using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrabbySlappy.Tests;

/// <summary>That what's allowed, refused and let go of gets there: for another code, with too much to say at once, with a part nobody
/// can read, and from another plugin on another thread.</summary>
internal static class Arrive {
    private const string Older = "TESTAOLD55";

    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        Codes(check);
        Full(check);
        Heard(check);
        Ipc(check);
        Queues(check);
    }

    private static void Is(List<string> wrong, string what, object? now, object? wanted) { if(!Equals(now, wanted)) wrong.Add($"{what}: {Show.Value(now)}, not {Show.Value(wanted)}"); }
    private static object? Of(object? it, string field) => Headless.Field(it!.GetType(), field)!.GetValue(it);

    // ---- Animation Sync for another code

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
        (h["letGoCount"], h["claimCount"], h["climaxSyncCount"], h["cleanSyncCount"], h["HairOff"]) = (9, 4, 3, 2, true);
        Wire.Wave(h);
        Wire.Ready(h);
        Wire.Props(h, (0, "rp_wine"));
        (h["animPluginAt"], h["animMine"]) = (Environment.TickCount64, Headless.New("AnimTold", ("To", new[] { Wire.PalUid })));
        h["animMineText"] = $"[[\"{Wire.PalUid}\"],77,\"Invented\",\"{string.Concat(Enumerable.Repeat(of, length))}\"]";
        h.Put("animNo", new object[] { Wire.OtherUid, 78 }, 1L);
        var text = Wire.Sent(h, "SendHands");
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
        var plain = Encoding.UTF8.GetByteCount(((StringBuilder)h.Call("HandsState", 0)!).ToString());
        int Without(int what) => plain - Encoding.UTF8.GetByteCount(((StringBuilder)h.Call("HandsState", what)!).ToString());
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
        Is(wrong, "one that fits, to the byte", Regex.Replace(fits, ",\"(duoSent|animSent)\":[\\d.]+", ""), "{\"t\":\"state\",\"d\":" + by.Call("HandsState", 0) + "}");
        // (more than even that: as before, nothing goes - and it's said, once)
        var said = new List<string>();
        var (nothing, _, too) = Sent(9000);
        Is(wrong, "far too much", nothing, "");
        Headless.Answer("IPluginLog.Warning", args => { said.Add(string.Join(" | ", args.OfType<string>())); return null; });
        var logging = Headless.PluginType.GetField("LoggingOn", Headless.Any)!;
        logging.SetValue(null, true);
        too["stateTooBigSaid"] = false;
        for(var i = 0; i < 3; i++) { (too["lastStateAt"], too["stateLookedAt"]) = (DateTime.MinValue, 0L); Is(wrong, "far too much, again", Wire.Sent(too, "SendHands"), ""); }
        logging.SetValue(null, false);
        Is(wrong, "times it's said", said.Count(l => l.Contains("too much to send")), 1);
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
        Is(wrong, "its bytes", h.Call("StateBytes", text), 3000);
        check("how long it is is counted in bytes", wrong, $"{wide.Length} characters, {much} bytes");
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
        foreach(var field in broken) Headless.Field(remote.GetType(), field)!.SetValue(remote, null);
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
        check("a part that can't be read: the rest is taken, what's refused and let go of first, one line for each", wrong, string.Join("; ", lines.Select(l => l.Trim())));

        // (what's too much to say is not said: no count of theirs done over again when it's back, nothing of theirs refused or let go of)
        wrong = new();
        h = Wire.Start();
        h["syncUid"] = "TESTASELF4";
        remote = ((IDictionary)h.Get("remotes")!)[Wire.PalUid]!;
        string State(string message) { using var d = JsonDocument.Parse(message); return d.RootElement.GetProperty("d").GetRawText(); }
        Wire.Hear(h, Wire.PalUid, State(Sent(0).State));
        string Asked() => string.Join(", ", new[] { "cleanAsked", "climaxAsked", "remoteClimaxes", "remoteHoleDrips", "remoteFluidStarts" }.Select(q => $"{((ICollection)h.Get(q)!).Count} {q}"));
        var (before, asked) = (Counts(remote), Asked());
        var least = Sent(6900).State;
        if(least.Length == 0) wrong.Add("nothing sent"); else { Wire.Hear(h, Wire.PalUid, State(least)); if(Words(least).Contains("jg")) wrong.Add("nothing left out"); }
        Is(wrong, "counts", Counts(remote), before);
        Is(wrong, "asked for", Asked(), asked);
        check("a state with looks left out, heard: no count of theirs moves", wrong, before);
    }
    private static string Counts(object remote) => string.Join(", ", new[] { "LetGoCount", "ClaimCount", "CleanCount", "ClimaxCount", "YankCount", "HairOff" }.Select(f => $"{f} {Show.Value(Of(remote, f))}"));

    // ---- other plugins

    private static void Ipc(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        object? Ask(string name, params object[] args) => h.Ipc["GrabbySlappy.Dps." + name].Answers!.DynamicInvoke(args);
        var pose = (IList)h.Get("dpsPose")!;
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
        Is(wrong, "cleaned", ((ICollection)h.Get("cleanAsked")!).Count, 32);
        var drips = ((IEnumerable)h.Get("remoteHoleDrips")!).Cast<object>().ToArray();
        Is(wrong, "dripping", drips.Length, 32);
        if(drips.Length > 0) Is(wrong, "the last of them kept", ((System.Runtime.CompilerServices.ITuple)drips[^1])[1], 1);
        var starts = ((IEnumerable)h.Get("remoteFluidStarts")!).Cast<object>().ToArray();
        Is(wrong, "started", starts.Length, 32);
        if(starts.Length > 0) Is(wrong, "the last of them kept (milk)", ((System.Runtime.CompilerServices.ITuple)starts[^1])[1], true);
        check("cleaned, dripping and starting over and over with nobody taking it: 32 wait, the newest", wrong, "so they do");

        // (with what they had on them shown here: each clean takes it off)
        wrong = new();
        h = Wire.Start();
        Wire.Hear(h, Wire.PalUid, "{\"v\":1,\"h\":[],\"cc\":0}");
        Headless.Set(Of(((IDictionary)h.Get("remotes")!)[Wire.PalUid], "KeptIn")!, "HandedOwner", 5u);
        for(var n = 1; n <= 400; n++) Wire.Hear(h, Wire.PalUid, $"{{\"v\":1,\"h\":[],\"cc\":{n}}}");
        Is(wrong, "waiting", ((ICollection)h.Get("keptSyncGot")!).Count, 256);
        check("cleaned over and over, what was on them to be taken off: 256 wait", wrong, "so they do");
    }
}
