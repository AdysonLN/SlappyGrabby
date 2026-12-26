using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// What every yes and no goes by, whatever it's about: one question at a time, a "once" that outlasts a blink, the defaults, whom
// nothing lands on.
public sealed partial class Plugin {
    // ---------------------------------------------------------------- one question at a time

    private sealed class ConsentWait {
        public string Id = string.Empty, Uid = string.Empty, Message = string.Empty;
        public int Token;
        public double Seen, ShownAt = -1;
        public bool Heard;   // (its sound's been played)
    }
    // (over by themselves after a while: before those that wait as long as it takes)
    private static bool ConsentTimed(string id) => id is "fight" or "undress" or "dpslive" or "duo";
    private readonly List<ConsentWait> consentLine = new();
    private const double ConsentStill = 0.45;   // (s: a question's buttons count once it's been up this long - not a click meant for the one before)
    private const double ConsentTurnFor = 12;   // (s: unanswered this long with others waiting - it goes to the end of the line)
    private const double ConsentGone = 0.3;     // (s: not asked any more)

    /// <summary>Whether it's this question's turn - whoever asks it asks every frame. Armed: its buttons count.</summary>
    private bool ConsentTurn(string id, string uid, string message, int token, out bool armed) {
        var now = clock.Elapsed.TotalSeconds;
        consentLine.RemoveAll(w => now - w.Seen > ConsentGone);
        var mine = consentLine.Find(w => w.Id == id && w.Uid == uid && w.Message == message && w.Token == token);
        if(mine == null) {
            var at = consentLine.Count;
            if(ConsentTimed(id)) for(at = Math.Min(1, at); at < consentLine.Count && ConsentTimed(consentLine[at].Id);) at++;   // (after the one that's up)
            consentLine.Insert(at, mine = new ConsentWait { Id = id, Uid = uid, Message = message, Token = token });
        }
        mine.Seen = now;
        var first = consentLine[0];
        if(first.ShownAt >= 0 && consentLine.Count > 1 && now - first.ShownAt > ConsentTurnFor) {
            consentLine.RemoveAt(0);
            first.ShownAt = -1;
            consentLine.Add(first);
            first = consentLine[0];
        }
        armed = false;
        if(first != mine) return false;
        if(mine.ShownAt < 0) mine.ShownAt = now;
        armed = now - mine.ShownAt >= ConsentStill;
        return true;
    }

    // ---------------------------------------------------------------- "once"

    private const double OnceLasts = 2;    // (s: what it was for let go of and taken up again within that - the same once, as with hands and leashes)
    private readonly Dictionary<(char Of, string Uid), double> onceAt = new();

    /// <summary>What a "once" was for is still on - or was a moment ago.</summary>
    private bool OnceOn(char of, string uid, bool on) {
        var now = clock.Elapsed.TotalSeconds;
        if(on) { onceAt[(of, uid)] = now; return true; }
        return onceAt.TryGetValue((of, uid), out var at) && now - at < OnceLasts;
    }

    // (someone gone for a moment only - a dropped connection, their clothes put on anew by another sync plugin: what you'd said yes
    // to once counts again when they're back, the very same one, in the same place. Paused or unpaired: not)
    private sealed record OnceKept(string Ident, ushort Place, double At, bool Hands, bool Leash, bool Balloon, bool Carry, bool Tail, bool Dps, DateTime? Kiss, (int Spot, bool Bottom)[] DpsFor, bool Lewd);
    private readonly Dictionary<string, OnceKept> onceKept = new();
    private const double OnceKeptFor = 20;

    private void ForgetOnce(string uid) => onceKept.Remove(uid);

    private void KeepOnce(string uid, RemotePlayer remote) {
        if(remote.Ident.Length == 0 || !config.Enabled || !Client.IsLoggedIn) return;   // (turned off, logged out: over)
        var kept = new OnceKept(remote.Ident, (ushort)Client.TerritoryType, clock.Elapsed.TotalSeconds, handsOnce.Contains(uid), leashOnce.Contains(uid), balloonOnce.Contains(uid),
            carryOnce.Contains(uid), tailDragOnce.Contains(uid), dpsOnce.Contains(uid), kissOnce.TryGetValue(uid, out var till) ? till : null,
            dpsOnceFor.Where(d => d.Uid == uid).Select(d => (d.Spot, d.Bottom)).ToArray(), lewdOnce.Contains(uid));
        if(kept is { Hands: false, Leash: false, Balloon: false, Carry: false, Tail: false, Dps: false, Kiss: null }) return;
        if(onceKept.Count > 32) onceKept.Clear();
        onceKept[uid] = kept;
    }

    /// <summary>(Turned off, logged out) every question gone, and every "once" with what's kept of it.</summary>
    private void ConsentsForget() {
        onceKept.Clear();
        consentLine.Clear();
        onceAt.Clear();
        lewdOnce.Clear();
        lewdDenied.Clear();
        dpsOnceFor.Clear();
        shotRefused = new();
    }

    private void OnceAgain(string uid, RemotePlayer remote) {
        if(!onceKept.Remove(uid, out var had) || had.Ident != remote.Ident || had.Place != (ushort)Client.TerritoryType || clock.Elapsed.TotalSeconds - had.At > OnceKeptFor) return;
        var now = DateTime.UtcNow;
        if(had.Hands) { handsOnce.Add(uid); handsJoinedAt[uid] = now; }
        if(had.Leash) { leashOnce.Add(uid); leashOnAt[uid] = now; }
        if(had.Balloon) { balloonOnce.Add(uid); balloonOnAt[uid] = now; }
        if(had.Carry) { carryOnce.Add(uid); OnceOn('c', uid, true); }
        if(had.Tail) { tailDragOnce.Add(uid); OnceOn('t', uid, true); }
        if(had.Dps) { dpsOnce.Add(uid); OnceOn('d', uid, true); foreach(var (spot, bottom) in had.DpsFor) dpsOnceFor.Add((uid, spot, bottom)); }
        if(had.Lewd && (had.Carry || had.Leash)) lewdOnce.Add(uid);
        if(had.Kiss is { } till) kissOnce[uid] = till;
    }

    // ---------------------------------------------------------------- what a yes is to

    // (a "once" to a DPS is to what was asked: that spot, that way round. Another one is asked about - what's been said yes to stays so till it's all over)
    private readonly HashSet<(string Uid, int Spot, bool Bottom)> dpsOnceFor = new();
    private int DpsAskKey(RemotePlayer remote, int hole, bool bottom) => (DpsHand(hole) ? DpsLeftHand : hole) + (remote.Dps.Anal.Contains((MyIdent(), hole, bottom)) ? 16 : 0);
    private bool DpsAcceptedFor(RemotePlayer remote, int hole, bool bottom) =>
        DpsAccepted(remote.Uid) && (!dpsOnce.Contains(remote.Uid) || DpsTicked(remote.Uid) || dpsOnceFor.Contains((remote.Uid, DpsAskKey(remote, hole, bottom), bottom)));
    private bool DpsTicked(string uid) => ConsentFor(uid, static p => p.DpsOk, static a => a.DpsOk, config.DefDpsOk);

    // (being carried, being on a leash: the 18+ ways of it are asked about on their own - unless their DPS is allowed, or you've said always to one)
    private readonly HashSet<string> lewdOnce = new();
    private readonly Dictionary<string, DateTime> lewdDenied = new();
    private bool LewdToldNo(string uid) => lewdDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow;
    private bool LewdOk(string uid) => lewdOnce.Contains(uid) || DpsTicked(uid) || ConsentFor(uid, static p => p.LewdOk, static a => a.LewdOk, false);
    private static bool LeashLewd(WantedLeash w) => !w.Balloon && (w.Crotch || TypePart(w.Skin) is "nipple" or "plug" or "cockring");
    private bool IAcceptLeash(string uid, WantedLeash w) => IAcceptLeash(uid, w.Balloon) && (!LeashLewd(w) || LewdOk(uid));

    private enum ConsentKind { Hands, Leash, Balloon, Carry, TailDrag, Lewd, Kiss, Undress, Dps, Toy, RemoteToy, Fight }

    // (a balloon goes by Carry for a yes, but is a leash when you say no)
    private void DenyConsent(ConsentKind kind, string uid) {
        var now = DateTime.UtcNow;
        switch(kind) {
            case ConsentKind.Hands: handsDenied[uid] = now.AddSeconds(15); break;
            case ConsentKind.Leash or ConsentKind.Balloon: leashDenied[uid] = now.AddSeconds(15); break;
            case ConsentKind.Carry or ConsentKind.TailDrag: carryDenied[uid] = now.AddSeconds(20); break;
            case ConsentKind.Lewd: lewdDenied[uid] = now.AddSeconds(60); break;
            case ConsentKind.Kiss: kissDenied[uid] = now.AddSeconds(20); break;
            case ConsentKind.Undress: undressDenied[uid] = now.AddSeconds(15); break;
            case ConsentKind.Dps or ConsentKind.Toy: dpsDenied[uid] = now.AddSeconds(20); break;
            case ConsentKind.RemoteToy: remoteToyDenied[uid] = now.AddSeconds(20); break;
            case ConsentKind.Fight: fightDenied[uid] = now.AddSeconds(15); break;
        }
    }

    // (Always sets their tick. With nowhere to keep it, only this once. A tick can cover
    // several requests, but a once is for just the one they made.)
    private void RecordConsent(ConsentKind kind, ConsentChoice answer, string uid, string name) {
        if(answer == ConsentChoice.Pending) return;
        if(answer == ConsentChoice.Deny) { DenyConsent(kind, uid); return; }
        SyncPair? pair = null;
        AutoPairPref? auto = null;
        if(answer == ConsentChoice.Always) {
            foreach(var p in config.SyncPairs) if(p.Uid == uid) { pair = p; break; }
            if(pair == null) auto = AutoPrefMakeForUid(uid, name);
        }
        switch(kind) {
            case ConsentKind.Hands:
                if(pair != null) pair.HandsOk = true;
                else if(auto != null) { auto.HandsOk = true; auto.Own |= OwnHands; }
                else handsOnce.Add(uid);
                if(answer == ConsentChoice.Once) handsJoinedAt[uid] = DateTime.UtcNow;
                break;
            case ConsentKind.Leash:
                if(pair != null) pair.LeashOk = true;
                else if(auto != null) { auto.LeashOk = true; auto.Own |= OwnLeash; }
                else leashOnce.Add(uid);
                if(answer == ConsentChoice.Once) leashOnAt[uid] = DateTime.UtcNow;
                break;
            case ConsentKind.Balloon:
            case ConsentKind.Carry:
            case ConsentKind.TailDrag:
                if(pair != null) pair.CarryOk = true;
                else if(auto != null) { auto.CarryOk = true; auto.Own |= OwnCarry; }
                else if(kind == ConsentKind.Balloon) balloonOnce.Add(uid);
                else if(kind == ConsentKind.TailDrag) tailDragOnce.Add(uid);
                else carryOnce.Add(uid);
                if(kind == ConsentKind.Balloon && answer == ConsentChoice.Once) balloonOnAt[uid] = DateTime.UtcNow;
                break;
            case ConsentKind.Lewd:
                if(pair != null) pair.LewdOk = true;
                else if(auto != null) auto.LewdOk = true;
                else lewdOnce.Add(uid);
                break;
            case ConsentKind.Kiss:
                if(pair != null) pair.KissOk = true;
                else if(auto != null) { auto.KissOk = true; auto.Own |= OwnKiss; }
                else kissOnce[uid] = DateTime.UtcNow.AddMinutes(10);
                break;
            case ConsentKind.Undress:
                if(pair != null) pair.UndressOk = true;
                else if(auto != null) { auto.UndressOk = true; auto.Own |= OwnUndress; }
                else undressOnce.Add(uid);
                break;
            case ConsentKind.Dps:
            case ConsentKind.Toy:
            case ConsentKind.RemoteToy:
                if(pair != null) pair.DpsOk = true;
                else if(auto != null) { auto.DpsOk = true; auto.Own |= OwnDps; }
                else if(kind == ConsentKind.Toy) toyOnce.Add(uid);
                else if(kind == ConsentKind.RemoteToy) remoteToyOnce.Add(uid);
                else dpsOnce.Add(uid);
                break;
        }
        if(answer == ConsentChoice.Always) Save();
    }

    // ---------------------------------------------------------------- an auto pair's choices, and the defaults

    private const int OwnHands = 1, OwnLeash = 2, OwnCarry = 4, OwnKiss = 8, OwnUndress = 16, OwnDps = 32, OwnTouch = 64;

    private int DiffersFromDefaults(AutoPairPref p) {
        var c = mainConfig;
        return (p.HandsOk != c.DefHandsOk ? OwnHands : 0) | (p.LeashOk != c.DefLeashOk ? OwnLeash : 0) | (p.CarryOk != c.DefCarryOk ? OwnCarry : 0) | (p.KissOk != c.DefKissOk ? OwnKiss : 0) |
            (p.UndressOk != c.DefUndressOk ? OwnUndress : 0) | (p.DpsOk != c.DefDpsOk ? OwnDps : 0) | (p.TouchOk != c.DefTouchOk ? OwnTouch : 0);
    }

    /// <summary>(As it loads, with every save) what you haven't set for an auto pair yourself goes by the Consent tab - as it is now, not as it was
    /// when they were written down.</summary>
    private void AutoPrefsFollow() {
        var c = mainConfig;
        foreach(var p in c.AutoPairPrefs) {
            if(p.Own < 0) p.Own = DiffersFromDefaults(p);   // (from before this)
            if((p.Own & OwnHands) == 0) p.HandsOk = c.DefHandsOk;
            if((p.Own & OwnLeash) == 0) p.LeashOk = c.DefLeashOk;
            if((p.Own & OwnCarry) == 0) p.CarryOk = c.DefCarryOk;
            if((p.Own & OwnKiss) == 0) p.KissOk = c.DefKissOk;
            if((p.Own & OwnUndress) == 0) p.UndressOk = c.DefUndressOk;
            if((p.Own & OwnDps) == 0) p.DpsOk = c.DefDpsOk;
            if((p.Own & OwnTouch) == 0) p.TouchOk = c.DefTouchOk;
        }
    }

    private string KnownIdentOf(string uid) {
        if(syncPeers.TryGetValue(uid, out var peer) && peer.Ident.Length > 0) return peer.Ident;
        foreach(var (ident, pin) in mainConfig.CodePins) if(pin.Uid == uid && (DateTime.UtcNow - pin.Seen).TotalDays < PinDays) return ident;
        return string.Empty;
    }

    /// <summary>(Added by their code, an auto pair till now) what you'd set for them goes along.</summary>
    private void TakeAutoChoices(SyncPair pair) {
        if(AutoPrefFor(KnownIdentOf(pair.Uid)) is not { } pref) return;
        var had = AutoPrefAs(pref, pair.Uid);
        (pair.HandsOk, pair.LeashOk, pair.CarryOk, pair.KissOk, pair.UndressOk, pair.DpsOk, pair.TouchOk) = (had.HandsOk, had.LeashOk, had.CarryOk, had.KissOk, had.UndressOk, had.DpsOk, had.TouchOk);
        (pair.PairEmotes, pair.AnimSync, pair.LewdOk) = (had.PairEmotes, had.AnimSync, had.LewdOk && pref.Uid == pair.Uid);
    }

    /// <summary>(Taken off the list) with another sync plugin still syncing them they're an auto pair from here on, who gets what everyone gets: what
    /// you'd refused them, and having paused them, stays.</summary>
    private void LeaveRefusals(SyncPair pair) {
        var c = mainConfig;
        // (what you'd allowed them as an auto pair before, and have taken back since: not allowed again)
        if(AutoPrefFor(KnownIdentOf(pair.Uid)) is { } before) {
            before.HandsOk &= pair.HandsOk; before.LeashOk &= pair.LeashOk; before.CarryOk &= pair.CarryOk; before.KissOk &= pair.KissOk;
            before.UndressOk &= pair.UndressOk; before.DpsOk &= pair.DpsOk; before.TouchOk &= pair.TouchOk; before.LewdOk &= pair.LewdOk;
            if(before.PairEmotes == Settings.EmotePolicy.Allow) before.PairEmotes = pair.PairEmotes;
            if(before.AnimSync == Settings.EmotePolicy.Allow) before.AnimSync = pair.AnimSync;
        }
        var no = (!pair.HandsOk && c.DefHandsOk ? OwnHands : 0) | (!pair.LeashOk && c.DefLeashOk ? OwnLeash : 0) | (!pair.CarryOk && c.DefCarryOk ? OwnCarry : 0) | (!pair.KissOk && c.DefKissOk ? OwnKiss : 0) |
            (!pair.UndressOk && c.DefUndressOk ? OwnUndress : 0) | (!pair.DpsOk && c.DefDpsOk ? OwnDps : 0) | (!pair.TouchOk && c.DefTouchOk ? OwnTouch : 0);
        if(no == 0 && !pair.Paused && pair.PairEmotes != Settings.EmotePolicy.Deny && pair.AnimSync != Settings.EmotePolicy.Deny) return;
        if(KnownIdentOf(pair.Uid) is not { Length: > 0 } ident) return;
        var pref = AutoPrefMake(ident, byIdent.TryGetValue(ident, out var who) && who != 0 ? NameOf(who) : pair.Note);
        pref.Paused |= pair.Paused;
        pref.Own |= no;
        if((no & OwnHands) != 0) pref.HandsOk = false;
        if((no & OwnLeash) != 0) pref.LeashOk = false;
        if((no & OwnCarry) != 0) pref.CarryOk = false;
        if((no & OwnKiss) != 0) pref.KissOk = false;
        if((no & OwnUndress) != 0) pref.UndressOk = false;
        if((no & OwnDps) != 0) pref.DpsOk = false;
        if((no & OwnTouch) != 0) pref.TouchOk = false;
        if(pair.PairEmotes == Settings.EmotePolicy.Deny) pref.PairEmotes = pair.PairEmotes;
        if(pair.AnimSync == Settings.EmotePolicy.Deny) pref.AnimSync = pair.AnimSync;
    }

    // ---------------------------------------------------------------- whom nothing of someone's lands on

    // (who shoots, whom it doesn't land on: their Touch is off for that one. The UI's, four times a second - read by the bone update)
    private volatile HashSet<(nint From, nint On)> shotRefused = new();
    private double shotRefusedAt = -1;
    private void UpdateShotRefused() {
        var at = clock.Elapsed.TotalSeconds;
        if(at - shotRefusedAt is >= 0 and < 0.25) return;
        shotRefusedAt = at;
        HashSet<(nint, nint)>? now = null;
        var me = SelfActor()?.Address ?? 0;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            if(me != 0 && !PairTouchAllowed(remote.Uid)) (now ??= new()).Add((remote.Owner, me));
            if(remote.Consent.TouchDenies.Count == 0) continue;
            if(me != 0 && remote.Consent.Refuses(MyIdent())) (now ??= new()).Add((me, remote.Owner));
            foreach(var other in remotes.Values)
                if(other != remote && other.Owner != 0 && IdentOf(other.Owner) is { Length: > 0 } theirs && remote.Consent.Refuses(theirs)) (now ??= new()).Add((other.Owner, remote.Owner));
        }
        if(now == null ? shotRefused.Count > 0 : !now.SetEquals(shotRefused)) shotRefused = now ?? new();
    }
}
