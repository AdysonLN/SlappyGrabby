using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using SlappyProps;

namespace GrabbySlappy;

// A bar's worth of props, told in what little room there is. Up to eight: each time, all of them ("rpp" - all an older plugin knows).
// More: what's in your hands, at something or just changed goes there; of the rest every word only has the number ("rps": it's there still) -
// and what it is, a few at a time beside the others ("rpd"): a few times over as it changes and as someone comes near, then now and then.
// (A word can be lost on its way, the relay keeps only the last: till it comes round again it stays there as it was.)
internal sealed partial class PropWords {
    private const int RpToldFirst = 8, RpTellMost = 1800;            // (props told of each time; letters of the others at once)
    private const double RpTellEvery = .35, RpTellRests = 5;         // (seconds: with something new to tell, with nothing)
    private const double RpToldAgain = .15;                          // (what rests is only looked over so often)
    private readonly List<RpItem> rpTelling = new();                 // (those told of a few at a time)
    private readonly HashSet<string> rpToldTo = new();
    private double rpTellAt;

    internal void NewSession(string uid) => rpToldTo.Remove(uid);
    internal bool AimedAt(long id) => rpAimedAt.Contains(id);

    internal static int RpSum(ReadOnlySpan<char> text) {
        var sum = 2166136261u;
        foreach(var c in text) sum = (sum ^ c) * 16777619u;
        return (int)((sum ^ sum >> 24) & 0xFFFFFF);
    }

    /// <summary>In a hand, between the lips, at something or used for it, slid along: told of each time.</summary>
    private bool RpTellNow(PropScene scene, RpItem item) => !item.P.Placed || item.P.Busy || item.Spilling || moving.Dragged(item.P.Id) || scene.Doing(item.P.Id) != null || rpAimedAt.Contains(item.P.Id);
    private readonly HashSet<long> rpAimedAt = new();

    private string RpTellAll(PropScene scene, nint mine) {
        var now = RpClock;
        rpTelling.Clear();
        rpAimedAt.Clear();
        foreach(var item in props.All) if(item.P.Owner == mine && !item.Going && !item.Test && item.PutBy < 0) {
            rpTelling.Add(item);
            if((scene.Doing(item.P.Id)?.Target ?? item.P.Pack?.Id ?? 0) is var on and not 0) rpAimedAt.Add(on);
        }
        foreach(var item in rpTelling) {
            if(moving.Waits(item)) continue;
            if(item.Told.Length > 0 && now >= item.ToldAt && now - item.ToldAt < RpToldAgain && !RpTellNow(scene, item)) continue;
            item.ToldAt = now;
            var told = RpTell(scene, item);
            if(told == item.Told) continue;
            (item.Told, item.ToldTimes, item.ToldNew) = (told, 0, now);
        }
        var text = new StringBuilder(",\"rpp\":[");
        var most = rpTelling.Count;
        if(most > RpToldFirst) {
            // (the first of them those that must be, then the ones changed last)
            rpTelling.Sort((a, b) => {
                bool x = RpTellNow(scene, a), y = RpTellNow(scene, b);
                return x != y ? x ? -1 : 1 : a.ToldNew != b.ToldNew ? b.ToldNew.CompareTo(a.ToldNew) : a.P.Id.CompareTo(b.P.Id);
            });
            most = Math.Max(RpToldFirst, rpTelling.Count(i => RpTellNow(scene, i)));
        }
        for(var i = 0; i < Math.Min(most, rpTelling.Count); i++) { if(i > 0) text.Append(','); text.Append(rpTelling[i].Told); }
        text.Append(']');
        rpTelling.RemoveRange(0, Math.Min(most, rpTelling.Count));
        if(rpTelling.Count == 0) return text.ToString();
        text.Append(",\"rps\":[");
        for(var i = 0; i < rpTelling.Count; i++) { if(i > 0) text.Append(','); text.Append(rpTelling[i].P.Id); }
        return text.Append(']').ToString();
    }

    /// <summary>(With what's just been put together: as much as there's room for beside it) the next few of the others - nothing, if it's not time.</summary>
    internal string RpTellSome(int room) {
        if(rpTelling.Count == 0) return string.Empty;
        // (someone who's just come has heard none of it)
        if(RpSomeoneNew() | RpAskedFor()) foreach(var item in props.All) item.ToldTimes = 0;
        var now = RpClock;
        if(rpTellAt > now + RpTellRests) rpTellAt = now;
        if(now < rpTellAt) return string.Empty;
        // (new: at once, a second after that, four after that)
        static bool Due(RpItem i, double now) => i.ToldTimes switch { 0 => true, 1 => now - i.ToldLast > 1, 2 => now - i.ToldLast > 4, _ => false };
        var due = rpTelling.Where(i => Due(i, now)).ToList();
        var rests = due.Count == 0;
        if(rests && now < rpTellAt + RpTellRests - RpTellEvery) return string.Empty;
        if(rests) due = rpTelling.ToList();
        due.Sort((a, b) => rests || a.ToldTimes == b.ToldTimes ? a.ToldLast.CompareTo(b.ToldLast) : a.ToldTimes.CompareTo(b.ToldTimes));
        var text = new StringBuilder(",\"rpd\":[");
        room = Math.Min(room, RpTellMost) - 1;
        var any = false;
        foreach(var item in due) {
            if(text.Length + item.Told.Length + 1 > room) continue;
            if(any) text.Append(',');
            text.Append(item.Told);
            any = true;
            item.ToldTimes = Math.Min(item.ToldTimes + 1, 3);
            item.ToldLast = now;
        }
        if(!any) return string.Empty;
        rpTellAt = now + RpTellEvery;
        return text.Append(']').ToString();
    }

    /// <summary>Somebody's not heard what some of yours are - they were still loading in as that was told: once more, now.</summary>
    private bool RpAskedFor() {
        var any = false; var now = Environment.TickCount64;
        foreach(var remote in remotes.Values) if(remote.Props.RpAsks && remote.Owner != 0 && now - remote.Props.RpAskedAt > 2500) { remote.Props.RpAskedAt = now; any = true; }
        return any;
    }
    /// <summary>,"rpa":1 - there's one of a pair's here that I don't know what it is. For a while: if it never comes, it's not to be had.</summary>
    private string RpAskFor() { foreach(var remote in remotes.Values) if(remote.Props.RpMissesFrom != 0 && remote.Owner != 0 && Environment.TickCount64 - remote.Props.RpMissesFrom < 15000) return ",\"rpa\":1"; return string.Empty; }

    private bool RpSomeoneNew() {
        var any = false;
        foreach(var uid in syncPeers.Keys) if(authorized(uid)) any |= rpToldTo.Add(uid); else rpToldTo.Remove(uid);
        rpToldTo.RemoveWhere(uid => !syncPeers.ContainsKey(uid));
        return any;
    }

    /// <summary>All a pair has, from one word of theirs: what's in it, and the others as last heard of.</summary>
    internal static List<RpSaid> RpHearAll(RemotePlayer remote, JsonElement d) {
        var known = remote.Props.RpKnown ??= new();
        var misses = false;
        void Hear(string name, List<RpSaid>? into) {
            if(!d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach(var one in list.EnumerateArray()) {
                if(into?.Count >= RpMost) return;
                var sum = RpSum(one.GetRawText());
                // (the same as it was: that one, not read again)
                if(one.ValueKind == JsonValueKind.Array && one.GetArrayLength() > 0 && one[0].NumInt32(out var number) && known.TryGetValue(number, out var had) && had.As == sum) { into?.Add(had.Said); continue; }
                if(ReadRpProp(one) is not { } said) continue;
                known[said.Number] = (sum, said);
                into?.Add(said);
            }
        }
        var all = new List<RpSaid>();
        Hear("rpp", all);
        Hear("rpd", null);
        var there = new HashSet<int>(all.Select(s => s.Number));
        if(d.TryGetProperty("rps", out var rest) && rest.ValueKind == JsonValueKind.Array)
            for(var i = 0; i < rest.GetArrayLength() && all.Count < RpMost; i++)
                if(rest[i].NumInt32(out var number) && there.Add(number)) { if(known.TryGetValue(number, out var it)) all.Add(it.Said); else misses = true; }   // (changed since: as it was till that's here. Not heard of yet: it's coming)
        remote.Props.RpMissesFrom = !misses ? 0 : remote.Props.RpMissesFrom != 0 ? remote.Props.RpMissesFrom : Environment.TickCount64;
        // (a number we don't know can take the place of one that's gone, leaving the count the same)
        if(misses || known.Count > there.Count) foreach(var gone in known.Keys) if(!there.Contains(gone)) known.Remove(gone);
        return all;
    }
}
