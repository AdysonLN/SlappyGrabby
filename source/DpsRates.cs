using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

// The DPS window's rows, each with a slider of its own: how fast a hand strokes or fingers, a mouth bobs or licks -
// while it's going. Moved by whoever's hand or mouth it is - or by the one it's on: asked of the owner's plugin, which
// goes by it and shows it to everyone, as it does its speeds all along (so both see the same, like the DPS speed).
// The speeds in the settings are where each starts: a new one begins from them again.
internal sealed class DpsRates(Scene scene, ActorSettings settings, TestToy testToy, Dictionary<string, RemotePlayer> remotes,
    DpsSession.People people, Func<nint, bool> localOne, Func<int, Settings, HandStroke> handStrokeOf) {
    private Settings config => settings.Yours();
    internal const int RateLeftHand = 0, RateRightHand = 1, RateBob = 2, RateLick = 3;
    internal static readonly (float Min, float Max)[] RateRange = { (10f, 240f), (10f, 240f), (10f, 120f), (10f, 150f) };

    // (yours, as changed while it goes - none: as set; and what was set when it was changed - set again since: that's the newer)
    private readonly float[] rateLive = { float.NaN, float.NaN, float.NaN, float.NaN };
    private readonly float[] rateLiveSetting = new float[4];

    private float RateSetting(int kind, Settings config) {
        var (min, max) = RateRange[kind];
        var set = kind switch { RateBob => config.OralBobSpeed, RateLick => config.OralLickSpeed, _ => handStrokeOf(kind, config).Speed };
        return float.IsFinite(set) ? Math.Clamp(set, min, max) : min;
    }

    /// <summary>How fast yours goes now (a minute): as changed in its row - else as set.</summary>
    internal float RateNow(int kind, Settings config) {
        if(kind is < 0 or > 3) return 0f;
        var set = RateSetting(kind, config);
        if(!ReferenceEquals(config, this.config)) return set;   // (an actor's own: the row is yours)
        var live = rateLive[kind];
        if(float.IsNaN(live) || Client.IsGPosing) return set;
        if(MathF.Abs(rateLiveSetting[kind] - set) > 0.01f) { rateLive[kind] = float.NaN; return set; }
        return live;
    }

    private void RateSet(int kind, float value) {
        if(kind is < 0 or > 3 || !float.IsFinite(value)) return;
        var (min, max) = RateRange[kind];
        rateLiveSetting[kind] = RateSetting(kind, config);
        rateLive[kind] = Math.Clamp(MathF.Round(value), min, max);
    }

    /// <summary>Your mouth's settings as they go now: the speeds as changed in the row.</summary>
    internal (bool Bob, float BobSpeed, float BobFrom, float BobTo, bool Lick, float LickSpeed, float LickLength, bool Tongue, float LickVolume) OralMine(Settings config) {
        var o = Oral.SettingsOf(config);
        o.BobSpeed = RateNow(RateBob, config);
        o.LickSpeed = RateNow(RateLick, config);
        return o;
    }

    // ---------------------------------------------------------------- asked of someone else's

    private sealed class RateWish { public float Value; public int N; public double At; }
    // (what you've asked of whose: their hand, their mouth - kept while that one's going with you)
    private readonly Dictionary<(string To, int Kind), RateWish> rateWishes = new();
    private int rateWishCount;
    private readonly Dictionary<(string Uid, int Kind), int> rateWishSeen = new();   // (theirs of yours: the last taken on)
    private volatile string rateWishText = string.Empty;

    private static bool RateFits(int kind, int which) => kind switch { RateLeftHand => which == DpsLeftHand, RateRightHand => which == DpsRightHand, _ => which == 2 };

    /// <summary>(The row) whose it is: yours to set (your hand, your mouth - your copy's mouth goes by yours).</summary>
    internal bool RateMine(nint owner, int kind) {
        var me = SelfActor()?.Address ?? 0;
        return owner != 0 && (owner == me || (localOne(owner) && kind >= RateBob));
    }

    /// <summary>(The row) a slider for it: yours - or a pair's whose plugin takes it.</summary>
    internal bool RateSlides(nint owner, int kind) => !Client.IsGPosing && (RateMine(owner, kind) || people.RemoteFor(owner) is { Speed.RatesTaken: true });

    /// <summary>(The row) how fast it goes: yours - or theirs as they show it (just moved by you: what you asked, till
    /// theirs has caught up).</summary>
    internal float RateShown(nint owner, int kind) {
        if(RateMine(owner, kind)) return RateNow(kind, config);
        if(people.IdentOf(owner) is { Length: > 0 } ident && rateWishes.TryGetValue((ident, kind), out var wish) && clock.Elapsed.TotalSeconds - wish.At < 1.5) return wish.Value;
        if(kind <= RateRightHand) return people.RemoteFor(owner)?.Hands[kind] is { Stroking: true } held ? held.Grip.StrokeSpeed : float.NaN;
        return settings.StyleOf(owner)?.Mouth.Oral is { } oral ? (kind == RateBob ? oral.BobSpeed : oral.LickSpeed) : float.NaN;
    }

    /// <summary>(The row's slider moved) yours: set - theirs: asked of them.</summary>
    internal void RateChange(nint owner, int kind, float value) {
        if(kind is < 0 or > 3 || !float.IsFinite(value)) return;
        var (min, max) = RateRange[kind];
        value = Math.Clamp(MathF.Round(value), min, max);
        if(RateMine(owner, kind)) { RateSet(kind, value); return; }
        if(people.IdentOf(owner) is not { Length: > 0 } ident) return;
        if(rateWishes.Count > 16) rateWishes.Clear();
        rateWishes[(ident, kind)] = new RateWish { Value = value, N = ++rateWishCount, At = clock.Elapsed.TotalSeconds };
        RateWishesChanged();
    }

    /// <summary>(The row's slider right-clicked) yours: back to as set - theirs: what you asked of them dropped (the
    /// slider shows theirs again; a speed they already took stays theirs - there's nothing to tell them to undo it).</summary>
    internal void RateReset(nint owner, int kind) {
        if(RateMine(owner, kind)) { rateLive[kind] = float.NaN; return; }
        if(people.IdentOf(owner) is { Length: > 0 } ident && rateWishes.Remove((ident, kind))) RateWishesChanged();
    }

    private void RateWishesChanged() {
        if(rateWishes.Count == 0) { rateWishText = string.Empty; return; }
        var text = new StringBuilder(",\"rw\":[");
        var first = true;
        foreach(var ((to, kind), wish) in rateWishes) {
            text.Append(first ? "[\"" : ",[\"").Append(to).Append("\",").Append(kind).Append(',').Append((int)wish.Value).Append(',').Append(wish.N).Append(']');
            first = false;
        }
        rateWishText = text.Append(']').ToString();
    }

    // ("rk": this plugin takes what's asked of it - an older one doesn't: no slider for theirs)
    internal string RateState() => !config.DpsOn || SelfLalafell ? string.Empty : ",\"rk\":1" + rateWishText;

    internal static void ReceiveRates(RemotePlayer remote, JsonElement d) {
        remote.Speed.RatesTaken = d.TryGetProperty("rk", out var rk) && rk.ValueKind == JsonValueKind.Number;
        (string To, int Kind, float Value, int N)[]? wishes = null;
        if(d.TryGetProperty("rw", out var rw) && rw.ValueKind == JsonValueKind.Array && rw.GetArrayLength() is > 0 and <= 16) {
            var list = new List<(string, int, float, int)>();
            foreach(var one in rw.EnumerateArray()) {
                if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != 4 || one[0].ValueKind != JsonValueKind.String || one[0].GetString() is not { Length: > 0 and <= 96 } to) continue;
                if(!one[1].NumInt32(out var kind) || kind is < 0 or > 3 || !one[2].NumSingle(out var value) || !float.IsFinite(value) || !one[3].NumInt32(out var n)) continue;
                list.Add((to, kind, value, n));
            }
            if(list.Count > 0) wishes = list.ToArray();
        }
        remote.Speed.RateWishes = wishes;
    }

    /// <summary>(Every frame, UI) yours back to as set once it's over; what you asked dropped once that one's over; what
    /// the one it's on asked of yours taken on.</summary>
    internal void UpdateRates() {
        var me = SelfActor()?.Address ?? 0;
        var used = new bool[4];
        foreach(var (from, on, which, _) in scene.Dps) {
            if(on == me && DpsLink.Hand(which)) used[which == DpsLeftHand ? RateLeftHand : RateRightHand] = true;
            if(which == 2 && (on == me || localOne(on))) used[RateBob] = used[RateLick] = true;
        }
        if(testToy.InHands) used[RateLeftHand] = used[RateRightHand] = true;
        for(var kind = 0; kind < 4; kind++) if(!used[kind] && !float.IsNaN(rateLive[kind])) rateLive[kind] = float.NaN;
        // (asked of someone: kept only while it's going with you)
        if(rateWishes.Count > 0) {
            List<(string, int)>? over = null;
            foreach(var key in rateWishes.Keys) {
                var going = false;
                foreach(var (from, on, which, _) in scene.Dps) if(from == me && on != me && RateFits(key.Kind, which) && people.IdentOf(on) == key.To) { going = true; break; }
                if(!going) (over ??= new()).Add(key);
            }
            if(over != null) { foreach(var key in over) rateWishes.Remove(key); RateWishesChanged(); }
        }
        // (asked of you - by the one your hand, your mouth is on: taken on, each change once)
        var mine = me != 0 ? Presence.MyIdent() : string.Empty;
        HashSet<(string, int)>? heard = null;
        if(mine.Length > 0 && config.Enabled && !SelfLalafell)
            foreach(var remote in remotes.Values) {
                if(remote.Owner == 0 || remote.Speed.RateWishes is not { Length: > 0 } wishes) continue;
                foreach(var wish in wishes) {
                    if(wish.To != mine) continue;
                    var with = false;
                    foreach(var (from, on, which, _) in scene.Dps) if(on == me && from == remote.Owner && RateFits(wish.Kind, which)) { with = true; break; }
                    if(!with) continue;
                    var key = (remote.Uid, wish.Kind);
                    (heard ??= new()).Add(key);
                    if(rateWishSeen.TryGetValue(key, out var seen) && seen == wish.N) continue;
                    rateWishSeen[key] = wish.N;
                    RateSet(wish.Kind, wish.Value);
                }
            }
        if(rateWishSeen.Count > 0) {
            List<(string, int)>? gone = null;
            foreach(var key in rateWishSeen.Keys) if(heard == null || !heard.Contains(key)) (gone ??= new()).Add(key);
            if(gone != null) foreach(var key in gone) rateWishSeen.Remove(key);
        }
    }
}
