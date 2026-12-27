using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>What may land on whom without a question: hands and slaps (Touch), thrown items, 18+ fluids. Each is a permission of its own,
/// yours for each pair and theirs for you, with what's said and heard of them.</summary>
internal sealed class TouchRules(Settings config, Pairs pairs, PairList pairList) {
    // ---- what of theirs may land on you

    /// <summary>This pair's grabs and slaps on you are taken (their Touch tick - on unless you took it off).</summary>
    internal bool PairTouchAllowed(string uid) => pairList.Chosen(uid, static p => p.TouchOk, static a => a.TouchOk, config.DefTouchOk);
    /// <summary>What this pair throws may hit you.</summary>
    internal bool PairThrowsAllowed(string uid) => pairList.Chosen(uid, static p => p.Throws, static a => a.Throws, config.DefThrows);
    /// <summary>This pair's 18+ fluids may land on you.</summary>
    internal bool PairFluidsAllowed(string uid) => pairList.Chosen(uid, static p => p.Fluids, static a => a.Fluids, config.DefFluids);

    // ---- their Touch tick off for you: your hands and slaps don't land on them at all - not on your side, not on
    // anyone's (hand holding has its own asking). Sent: whom you've got it off for ("tx").
    internal bool TouchRefused(nint actor) => PairOf(actor) is { } theirs && Presence.MyIdent() is { Length: > 0 } mine && theirs.Consent.Refuses(mine);
    /// <summary>What you throw isn't to hit them.</summary>
    internal bool ThrowsRefused(nint actor) => PairOf(actor) is { } theirs && Presence.MyIdent() is { Length: > 0 } mine && theirs.Consent.RefusesThrows(mine);
    /// <summary>Your 18+ fluids aren't to land on them.</summary>
    internal bool FluidsRefused(nint actor) => PairOf(actor) is { } theirs && Presence.MyIdent() is { Length: > 0 } mine && theirs.Consent.RefusesFluids(mine);
    private RemotePlayer? PairOf(nint actor) => pairs.For(pairs.PairOfCopy(actor) is var r and not 0 ? r : actor);

    // ---------------------------------------------------------------- whom nothing of someone's lands on

    // (who shoots, whom it doesn't land on: their fluids are off for that one. The UI's, four times a second - read by the bone update)
    private volatile HashSet<(nint From, nint On)> shotRefused = new();
    internal IReadOnlySet<(nint From, nint On)> ShotRefusals => shotRefused;
    internal void ClearShotRefusals() => shotRefused = new();
    private double shotRefusedAt = -1;
    internal void UpdateShotRefused() {
        var at = clock.Elapsed.TotalSeconds;
        if(at - shotRefusedAt is >= 0 and < 0.25) return;
        shotRefusedAt = at;
        HashSet<(nint, nint)>? now = null;
        var me = SelfActor()?.Address ?? 0;
        foreach(var remote in pairs.All) {
            if(remote.Owner == 0) continue;
            if(me != 0 && !PairFluidsAllowed(remote.Uid)) (now ??= new()).Add((remote.Owner, me));
            if(!remote.Consent.RefusesSomeFluids) continue;
            if(me != 0 && remote.Consent.RefusesFluids(Presence.MyIdent())) (now ??= new()).Add((me, remote.Owner));
            foreach(var other in pairs.All)
                if(other != remote && other.Owner != 0 && pairs.IdentOf(other.Owner) is { Length: > 0 } theirs && remote.Consent.RefusesFluids(theirs)) (now ??= new()).Add((other.Owner, remote.Owner));
        }
        if(now == null ? shotRefused.Count > 0 : !now.SetEquals(shotRefused)) shotRefused = now ?? new();
    }

    // ---- said and heard

    // ("*": everyone, but those in "txo" - when that's the shorter list. An older version reads the first 16 names: whose hand is on you, first)
    // (thrown items and 18+ fluids: "ntw" and "nfl", the same way. Not said: as "tx", which is all an older version has - so only where the answer
    // is another one for somebody around, and then also if nobody's refused)
    internal string TouchState() => Refusals("tx", What.Hands) +
        (UnlikeTouch(What.Throws) ? Refusals("ntw", What.Throws, always: true) : string.Empty) +
        (UnlikeTouch(What.Fluids) ? Refusals("nfl", What.Fluids, always: true) : string.Empty);

    // (told apart by a name: passing the methods along would make garbage with each state)
    private enum What { Hands, Throws, Fluids }

    private bool Allowed(What what, string uid) => what switch {
        What.Throws => PairThrowsAllowed(uid), What.Fluids => PairFluidsAllowed(uid), _ => PairTouchAllowed(uid)
    };

    private bool UnlikeTouch(What what) {
        foreach(var remote in pairs.All) if(remote.Owner != 0 && Allowed(what, remote.Uid) != PairTouchAllowed(remote.Uid)) return true;
        return false;
    }

    private string Refusals(string word, What what, bool always = false) {
        List<(bool On, string Ident)>? no = null;
        List<string>? yes = null;
        var self = SelfActor()?.Address ?? 0;
        foreach(var remote in pairs.All) {
            if(remote.Owner == 0 || pairs.IdentOf(remote.Owner) is not { Length: > 0 } ident) continue;
            if(Allowed(what, remote.Uid)) { (yes ??= new()).Add(ident); continue; }
            var mine = Presence.MyIdent();
            (no ??= new()).Add((self != 0 && Array.Exists(remote.Grabs.Wanted, w => w != null && w.To == mine), ident));
        }
        if(no == null) return always ? $",\"{word}\":[]" : string.Empty;
        no.Sort((a, b) => a.On != b.On ? b.On.CompareTo(a.On) : string.CompareOrdinal(a.Ident, b.Ident));
        static string List(IEnumerable<string> names) => string.Join(',', names.Select(i => $"\"{i}\""));
        if(no.Count <= 16 || no.Count <= (yes?.Count ?? 0) + 16) return $",\"{word}\":[" + List(no.Select(n => n.Ident).Take(TouchNames)) + "]";
        yes?.Sort(string.CompareOrdinal);
        return $",\"{word}\":[" + List(no.Select(n => n.Ident).Take(15).Append("*")) + "]" + (yes == null ? string.Empty : $",\"{word}o\":[" + List(yes.Take(TouchNames)) + "]");
    }
    private const int TouchNames = 120;

    internal void ReceiveTouch(RemotePlayer remote, JsonElement d) {
        static void Names(JsonElement d, string name, HashSet<string> into) {
            into.Clear();
            if(!d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach(var one in list.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } who && into.Count < TouchNames) into.Add(who);
        }
        Names(d, "tx", remote.Consent.TouchDenies);
        Names(d, "txo", remote.Consent.TouchAllows);
        remote.Consent.Throws = Own(d, "ntw");
        remote.Consent.Fluids = Own(d, "nfl");
        static RefusedBy? Own(JsonElement d, string word) {
            if(!d.TryGetProperty(word, out var list) || list.ValueKind != JsonValueKind.Array) return null;
            var said = new RefusedBy(new(), new());
            Names(d, word, said.Denies);
            Names(d, word + "o", said.Allows);
            return said;
        }
    }
}
