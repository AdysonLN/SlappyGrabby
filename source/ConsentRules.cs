using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// What every yes and no goes by, whatever it's about: one question at a time, a "once" that outlasts a blink, the defaults, whom
// nothing lands on.
internal sealed partial class Consents {
    internal sealed record PairSources(Func<string> Uid, IReadOnlyDictionary<string, PeerInfo> Peers, Dictionary<string, nint> ByIdent, double PinDays,
        Func<string, AutoPairPref?> AutoPrefFor, Func<string, string, AutoPairPref> AutoPrefMake, Func<AutoPairPref, string, AutoPairPref> AutoPrefAs,
        Func<string, AutoPairPref?> AutoPrefForUid, Func<string, string, AutoPairPref?> AutoPrefMakeForUid);

    internal sealed record Participants(Func<nint, RemotePlayer?> RemoteFor, Func<nint, nint> PairOfCopy, Func<nint, string> NameOf,
        Func<nint, string> IdentOf, Func<RemotePlayer, Someone> Who, Func<nint, bool> IsPlayer, Func<nint, bool> IsPair, Func<nint, bool> LocalOne,
        Func<bool> StrangersTest, Func<RemotePlayer, bool> IAskHands, Action<nint> ReleaseHandsOn);

    internal sealed record LeashActions(List<LeashLine> Lines, Func<LeashLine?, bool> FreeFor,
        Action<LeashLine> TakeOff, Action Slipped);

    private readonly Settings config;
    private readonly Dictionary<string, RemotePlayer> remotes;
    private readonly PairSources pairs;
    private readonly Participants around;
    private readonly LeashActions leashes;
    private readonly Action save;

    internal Consents(Settings config, Dictionary<string, RemotePlayer> remotes, PairSources pairs, Participants around, LeashActions leashes, Action save) {
        this.config = config;
        this.remotes = remotes;
        this.pairs = pairs;
        this.around = around;
        this.leashes = leashes;
        this.save = save;
    }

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
    private sealed record OnceKept(string Ident, ushort Place, double At, bool Hands, bool Leash, bool Balloon, bool Carry, bool Tail, bool Dps, DateTime? Kiss, (int Spot, bool Bottom)[] DpsFor, bool Lewd, bool Leash18);
    private readonly Dictionary<string, OnceKept> onceKept = new();
    private const double OnceKeptFor = 20;

    internal void ForgetOnce(string uid) => onceKept.Remove(uid);

    private void KeepOnce(string uid, RemotePlayer remote) {
        if(remote.Ident.Length == 0 || !config.Enabled || !Client.IsLoggedIn) return;   // (turned off, logged out: over)
        var kept = new OnceKept(remote.Ident, (ushort)Client.TerritoryType, clock.Elapsed.TotalSeconds, handsOnce.Contains(uid), leashOnce.Contains(uid), balloonOnce.Contains(uid),
            carryOnce.Contains(uid), tailDragOnce.Contains(uid), dpsOnce.Contains(uid), kissOnce.TryGetValue(uid, out var till) ? till : null,
            dpsOnceFor.Where(d => d.Uid == uid).Select(d => (d.Spot, d.Bottom)).ToArray(), lewdOnce.Contains(uid), leash18Once.Contains(uid));
        if(kept is { Hands: false, Leash: false, Balloon: false, Carry: false, Tail: false, Dps: false, Kiss: null }) return;
        if(onceKept.Count > 32) onceKept.Clear();
        onceKept[uid] = kept;
    }

    // (another character can arrive under the same code before the next frame. Only OnceAgain may bring a yes back)
    internal void DropConsent(string uid, RemotePlayer remote) {
        KeepOnce(uid, remote);
        handsOnce.Remove(uid);
        handsJoinedAt.Remove(uid);
        leashOnce.Remove(uid);
        leash18Once.Remove(uid);
        leashOnAt.Remove(uid);
        balloonOnce.Remove(uid);
        balloonOnAt.Remove(uid);
        carryOnce.Remove(uid);
        tailDragOnce.Remove(uid);
        kissOnce.Remove(uid);
        lewdOnce.Remove(uid);
        dpsOnce.Remove(uid);
        if(dpsOnceFor.Count > 0) dpsOnceFor.RemoveWhere(d => d.Uid == uid);
        toyOnce.Remove(uid);
        remoteToyOnce.Remove(uid);
        ForgetUndress(uid);
        if(handsAsking == uid) EndHandsAsk();
        if(leashAsking == uid) EndLeashAsk();
        if(carryAsking == uid) EndCarryAsk();
        if(kissAsking == uid) kissAsking = string.Empty;
        if(dpsAsking == uid) EndDpsAsk();
        if(fightAsking == uid) EndFightAsk();
    }

    /// <summary>Stop All ends a "once" even if they haven't used it yet or are away for a moment.</summary>
    internal void EndOneTimePermissions() {
        onceKept.Clear();
        onceAt.Clear();
        handsOnce.Clear();
        handsJoinedAt.Clear();
        leashOnce.Clear();
        leash18Once.Clear();
        leashOnAt.Clear();
        balloonOnce.Clear();
        balloonOnAt.Clear();
        carryOnce.Clear();
        tailDragOnce.Clear();
        lewdOnce.Clear();
        kissOnce.Clear();
        undressOnce.Clear();
        dpsOnce.Clear();
        dpsOnceFor.Clear();
        toyOnce.Clear();
        remoteToyOnce.Clear();
        // (a notification's answer can still be waiting for the next frame)
        foreach(var (id, toast) in consentToasts)
            if(toast.Answer == ConsentChoice.Once) {
                consentToasts.Remove(id);
                toast.Close();
            }
    }

    /// <summary>(Turned off, logged out) every question gone, and every "once" with what's kept of it.</summary>
    internal void ConsentsForget() {
        EndOneTimePermissions();
        consentLine.Clear();
        lewdDenied.Clear();
        fightDenied.Clear();
        shotRefused = new();
    }

    internal void OnceAgain(string uid, RemotePlayer remote) {
        if(!onceKept.Remove(uid, out var had) || had.Ident != remote.Ident || had.Place != (ushort)Client.TerritoryType || clock.Elapsed.TotalSeconds - had.At > OnceKeptFor) return;
        var now = DateTime.UtcNow;
        if(had.Hands) { handsOnce.Add(uid); handsJoinedAt[uid] = now; }
        if(had.Leash) { leashOnce.Add(uid); leashOnAt[uid] = now; }
        if(had.Balloon) { balloonOnce.Add(uid); balloonOnAt[uid] = now; }
        if(had.Carry) { carryOnce.Add(uid); OnceOn('c', uid, true); }
        if(had.Tail) { tailDragOnce.Add(uid); OnceOn('t', uid, true); }
        if(had.Dps) { dpsOnce.Add(uid); OnceOn('d', uid, true); foreach(var (spot, bottom) in had.DpsFor) dpsOnceFor.Add((uid, spot, bottom)); }
        if(had.Lewd && had.Carry) lewdOnce.Add(uid);
        if(had.Leash18 && had.Leash) leash18Once.Add(uid);
        if(had.Kiss is { } till) kissOnce[uid] = till;
    }

    // ---------------------------------------------------------------- what a yes is to

    // (a "once" to a DPS is to what was asked: that spot, that way round. Another one is asked about - what's been said yes to stays so till it's all over)
    private readonly HashSet<(string Uid, int Spot, bool Bottom)> dpsOnceFor = new();
    private int DpsAskKey(RemotePlayer remote, int hole, bool bottom) => hole + (remote.Dps.Anal.Contains((Presence.MyIdent(), hole, bottom)) ? 16 : 0);
    internal bool DpsAcceptedFor(RemotePlayer remote, int hole, bool bottom) =>
        DpsAccepted(remote.Uid) && (!dpsOnce.Contains(remote.Uid) || DpsTicked(remote.Uid) || dpsOnceFor.Contains((remote.Uid, DpsAskKey(remote, hole, bottom), bottom)));
    private bool DpsTicked(string uid) => ConsentFor(uid, static p => p.DpsOk, static a => a.DpsOk, config.DefDpsOk);

    // (a request that gets a no without a question: Auto deny - or 18+ options are out of sight. Someone who's allowed it doesn't ask, so that stays.
    // Toys go by DPS)
    internal bool DeclinesDps => config.AutoDenyDps && !config.DefDpsOk || !AdultOptions.AdultShown(config);
    internal bool DeclinesUndress => config.AutoDenyUndress && !config.DefUndressOk || !AdultOptions.AdultShown(config);

    // (being carried, being on a leash: the 18+ ways of it are asked about on their own - unless their DPS is allowed, or you've said always to one)
    private readonly HashSet<string> lewdOnce = new();   // (carried upside down)
    private readonly HashSet<string> leash18Once = new();
    private readonly Dictionary<string, DateTime> lewdDenied = new();
    internal bool LewdToldNo(string uid) => lewdDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow;
    private bool LewdTicked(string uid) => DpsTicked(uid) || ConsentFor(uid, static p => p.LewdOk, static a => a.LewdOk, false);
    internal bool LewdOk(string uid) => lewdOnce.Contains(uid) || LewdTicked(uid);
    internal void LewdUnticked(string uid) {
        lewdOnce.Remove(uid);
        leash18Once.Remove(uid);
        if(onceKept.TryGetValue(uid, out var had)) onceKept[uid] = had with { Lewd = false, Leash18 = false };
    }
    private static bool LeashLewd(WantedLeash w) => !w.Balloon && (w.Crotch || LewdType(TypePart(w.Skin)));
    internal bool IAcceptLeash(string uid, WantedLeash w) => IAcceptLeash(uid, w.Balloon) && (!LeashLewd(w) || leash18Once.Contains(uid) || LewdTicked(uid));

    internal enum ConsentKind { Hands, Leash, Balloon, Carry, TailDrag, Lewd, Kiss, Undress, Dps, Toy, RemoteToy, Fight, Leash18 }

    // (a balloon goes by Carry for a yes, but is a leash when you say no)
    internal void DenyConsent(ConsentKind kind, string uid) {
        var now = DateTime.UtcNow;
        switch(kind) {
            case ConsentKind.Hands: handsDenied[uid] = now.AddSeconds(15); break;
            case ConsentKind.Leash or ConsentKind.Leash18 or ConsentKind.Balloon: leashDenied[uid] = now.AddSeconds(15); break;
            case ConsentKind.Carry or ConsentKind.TailDrag: carryDenied[uid] = now.AddSeconds(20); break;
            case ConsentKind.Lewd: lewdDenied[uid] = now.AddSeconds(60); break;
            case ConsentKind.Kiss: kissDenied[uid] = now.AddSeconds(20); break;
            case ConsentKind.Undress: undressDenied[uid] = now.AddSeconds(15); break;
            case ConsentKind.Dps or ConsentKind.Toy: dpsDenied[uid] = now.AddSeconds(20); break;
            case ConsentKind.RemoteToy: remoteToyDenied[uid] = now.AddSeconds(20); break;
            case ConsentKind.Fight:
                foreach(var (told, till) in fightDenied) if(till <= now) fightDenied.Remove(told);
                fightDenied[uid] = now.AddSeconds(15);
                break;
        }
    }

    // (Always sets their tick. With nowhere to keep it, only this once. A tick can cover
    // several requests, but a once is for just the one they made.)
    internal void RecordConsent(ConsentKind kind, ConsentChoice answer, string uid, string name) {
        if(answer == ConsentChoice.Pending) return;
        if(answer == ConsentChoice.Deny) { DenyConsent(kind, uid); return; }
        SyncPair? pair = null;
        AutoPairPref? auto = null;
        if(answer == ConsentChoice.Always) {
            foreach(var p in config.SyncPairs) if(p.Uid == uid) { pair = p; break; }
            if(pair == null) auto = pairs.AutoPrefMakeForUid(uid, name);
        }
        switch(kind) {
            case ConsentKind.Hands:
                if(pair != null) pair.HandsOk = true;
                else if(auto != null) { auto.HandsOk = true; auto.Own |= OwnHands; }
                else handsOnce.Add(uid);
                if(answer == ConsentChoice.Once) handsJoinedAt[uid] = DateTime.UtcNow;
                break;
            case ConsentKind.Leash or ConsentKind.Leash18:
                if(pair != null) pair.LeashOk = true;
                else if(auto != null) { auto.LeashOk = true; auto.Own |= OwnLeash; }
                else {
                    leashOnce.Add(uid);
                    leashOnAt[uid] = DateTime.UtcNow;
                }
                if(kind == ConsentKind.Leash18) {
                    if(pair != null) pair.LewdOk = true;
                    else if(auto != null) auto.LewdOk = true;
                    else leash18Once.Add(uid);
                }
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
        if(answer == ConsentChoice.Always) save();
    }

    private readonly HashSet<string> carryOnce = new();
    private readonly HashSet<string> tailDragOnce = new();   // (a yes once to being dragged by the tail: its own - not one to being carried)
    private readonly Dictionary<string, DateTime> carryDenied = new();
    private string carryAsking = string.Empty;

    private bool CarryWhitelisted(string uid) => ConsentFor(uid, static p => p.CarryOk, static a => a.CarryOk, config.DefCarryOk);

    /// <summary>What you've set for someone: a pair's own ticks - an auto pair's - and for anyone you've set nothing for
    /// yet, your default (the cog's Consent tab).</summary>
    private bool ConsentFor(string uid, Func<SyncPair, bool> pair, Func<AutoPairPref, bool> auto, bool unset) {
        foreach(var p in config.SyncPairs) if(p.Uid == uid) return pair(p);
        return pairs.AutoPrefForUid(uid) is { } known ? auto(known) : unset;
    }

    internal bool CarryToldNo(string uid, DateTime now) => carryDenied.TryGetValue(uid, out var until) && until > now;
    internal bool CarryCanAsk(string uid, string asking) => !CarryToldNo(uid, DateTime.UtcNow) && (asking.Length == 0 || uid == carryAsking);
    internal void EndCarryAsk() => carryAsking = string.Empty;
    internal bool CarryAccepted(string uid) => !CarryToldNo(uid, DateTime.UtcNow) && (carryOnce.Contains(uid) || CarryWhitelisted(uid));
    // (dragged by the tail: the same tick and no, its own yes once)
    internal bool TailDragAccepted(string uid) => !CarryToldNo(uid, DateTime.UtcNow) && (tailDragOnce.Contains(uid) || CarryWhitelisted(uid));

    internal void EndCarryConsent(string uid, bool tail) {
        DenyConsent(ConsentKind.Carry, uid);
        carryOnce.Remove(uid);
        if(tail) tailDragOnce.Remove(uid);
    }

    internal void KeepCarryOnce(string mine, nint self) {
        if(carryOnce.Count > 0 || tailDragOnce.Count > 0) KeepOnce(mine, self);   // (apart: what it looks with is made anew each time)
    }

    private void KeepOnce(string mine, nint self) {
        carryOnce.RemoveWhere(uid => !OnceOn('c', uid, remotes.TryGetValue(uid, out var r) && r.Carry.Has(mine)));
        tailDragOnce.RemoveWhere(uid => !OnceOn('t', uid, remotes.TryGetValue(uid, out var r) && DragsMyTail(r, self, false)));
    }

    internal void DrawCarryPrompt(string asking, ConsentKind kind) {
        carryAsking = asking;
        if(asking.Length == 0 || !remotes.TryGetValue(asking, out var remote) || remote.Owner == 0) return;
        var name = around.NameOf(remote.Owner);
        if(config.AutoDenyCarry && !config.DefCarryOk) {
            DenyConsent(ConsentKind.Carry, carryAsking);
            if(LoggingOn) Log.Information($"[carry] {APair(remote.Uid)}: denied (auto)");
            EndCarryAsk();
            return;
        }
        if(kind == ConsentKind.Lewd) {
            var so = config.AutoDenyDps && !config.DefDpsOk ? ConsentChoice.Deny : ConsentPrompt("carry", remote, name, "wants to carry you upside down (18+).");
            RecordConsent(ConsentKind.Lewd, so, carryAsking, name);
            if(so != ConsentChoice.Pending) EndCarryAsk();
            return;
        }
        var message = kind == ConsentKind.TailDrag ? "wants to drag you along by your tail." : "wants to pick you up and carry you.";
        var answer = ConsentPrompt("carry", remote, name, message);
        if(answer == ConsentChoice.Pending) return;
        RecordConsent(kind, answer, carryAsking, name);
        if(answer == ConsentChoice.Always) Log.Information($"[carry] {APair(remote.Uid)}: accepted always");
        else if(answer == ConsentChoice.Once) Log.Information($"[carry] {APair(remote.Uid)}: accepted");
        else Log.Information($"[carry] {APair(remote.Uid)}: denied");
        EndCarryAsk();
    }

    // ---- being kissed by a pair: only once it's agreed - like being carried or leashed. Always (their Kiss tick), once
    // (good while the kisses keep coming - ten minutes after the last), or no (not asked again for 20 seconds; on their
    // side kissing you doesn't work at all meanwhile). Sent: whose kisses you take ("kyk") and whose you've refused ("kyn").
    private readonly Dictionary<string, DateTime> kissOnce = new(), kissDenied = new();
    private string kissAsking = string.Empty;
    private DateTime kissAskTill;

    private bool KissWhitelisted(string uid) => ConsentFor(uid, static p => p.KissOk, static a => a.KissOk, config.DefKissOk);
    /// <summary>Their Touch off: no kiss either, and nobody's asked - unless you've ticked their kisses all the same.</summary>
    internal bool KissOff(string uid) => !PairTouchAllowed(uid) && !KissWhitelisted(uid);
    internal bool KissToldNo(string uid, DateTime now) => kissDenied.TryGetValue(uid, out var until) && until > now;
    internal bool KissAccepted(string uid) => !PassedOut.Me && !KissToldNo(uid, DateTime.UtcNow) &&
        (KissWhitelisted(uid) || (kissOnce.TryGetValue(uid, out var good) && good > DateTime.UtcNow));

    internal bool TakeKiss(string uid, DateTime now, ref string asking) {
        if(!KissAccepted(uid)) {
            if(!KissToldNo(uid, now) && (asking.Length == 0 || uid == kissAsking)) asking = uid;
            return false;
        }
        if(kissOnce.ContainsKey(uid)) kissOnce[uid] = now.AddMinutes(10);
        return true;
    }

    // (the question stays up a little after their lips have gone - a quick peck is still asked about)
    internal void KeepKissAsk(string asking, DateTime now) {
        if(asking.Length > 0) { kissAsking = asking; kissAskTill = now.AddSeconds(15); }
        else if(kissAsking.Length > 0 && (now > kissAskTill || KissAccepted(kissAsking))) kissAsking = string.Empty;
    }

    internal void DrawKissPrompt() {
        if(kissAsking.Length == 0 || !remotes.TryGetValue(kissAsking, out var remote) || remote.Owner == 0) return;
        var name = around.NameOf(remote.Owner);
        if(PassedOut.Me || config.AutoDenyKiss && !config.DefKissOk) { DenyConsent(ConsentKind.Kiss, kissAsking); kissAsking = string.Empty; return; }
        var message = "wants to kiss you.";
        var answer = ConsentPrompt("kiss", remote, name, message);
        if(answer == ConsentChoice.Pending) return;
        RecordConsent(ConsentKind.Kiss, answer, kissAsking, name);
        kissAsking = string.Empty;
    }

    // (consent, as whoever it's done to)
    private readonly HashSet<string> dpsOnce = new();
    private readonly Dictionary<string, DateTime> dpsDenied = new();
    // (one you ended that they'd started: told no only till their game's ended it - then free to start again at once)
    private readonly HashSet<string> dpsEndedSoft = new();
    private const double DpsEndHoldSeconds = 8;

    private string dpsAsking = string.Empty;

    /// <summary>Anything of this side's is with that one.</summary>
    private static bool DpsLinked(DpsSide side, string with) {
        foreach(var link in side.Links) if(link.To == with) return true;
        return false;
    }

    internal void EndDpsConsent(string uid, bool toy) {
        if(toy) toyOnce.Remove(uid);
        dpsDenied[uid] = DateTime.UtcNow.AddSeconds(DpsEndHoldSeconds);
        dpsEndedSoft.Add(uid);
        dpsOnce.Remove(uid);
    }

    // (ones you ended: their game's dropped it - the no's over, they can start one again right away)
    internal void CheckEndedDps(string mine) {
        foreach(var uid in dpsEndedSoft) {
            var still = remotes.TryGetValue(uid, out var r) && DpsLinked(r.Dps, mine);
            if(!still) dpsDenied.Remove(uid);
            if(!still || !DpsToldNo(uid)) dpsEndedSoft.Remove(uid);
        }
    }

    internal void EndDpsAsk() => dpsAsking = string.Empty;

    internal void CheckDpsRequests(string mine, string asking) {
        foreach(var uid in dpsOnce) if(!OnceOn('d', uid, remotes.TryGetValue(uid, out var r) && DpsLinked(r.Dps, mine))) dpsOnce.Remove(uid);
        if(dpsOnceFor.Count > 0) dpsOnceFor.RemoveWhere(d => !dpsOnce.Contains(d.Uid));
        dpsAsking = asking;
    }

    private bool DpsBlocked(RemotePlayer remote) =>
        PassedOut.Me || remote.Owner == 0 || SelfActor() == null || DpsToldNo(remote.Uid);

    internal bool DpsOkFrom(RemotePlayer remote) => !DpsBlocked(remote) && DpsTicked(remote.Uid);

    // (a DPS you started or agreed to once: only that hand on that spot, while it's going)
    internal bool StrokeOkFrom(RemotePlayer remote, nint self, WantedHold hand, DpsLinks links) {
        if(DpsBlocked(remote)) return false;
        if(DpsTicked(remote.Uid)) return true;
        if(hand.Zone != PenisZone) return false;
        var which = hand.Side == 0 ? DpsLeftHand : DpsRightHand;
        foreach(var link in links)
            if(link.From == self && link.On == remote.Owner && link.Which == which && link.Anal == hand.FingerAnal) return true;
        return false;
    }

    internal bool DpsAccepted(string uid) => !PassedOut.Me && !DpsToldNo(uid) && (dpsOnce.Contains(uid) || DpsTicked(uid));

    // (stay with the same pair, and the first spot they asked about)
    internal bool DpsCanAsk(string uid, string asking) =>
        !DpsToldNo(uid) && (asking.Length == 0 || (uid == dpsAsking && asking != dpsAsking));

    internal void RecordDpsConsent(RemotePlayer remote, ConsentChoice answer, string name, int hole, bool bottom) {
        RecordConsent(ConsentKind.Dps, answer, remote.Uid, name);
        // (Always, and nowhere to keep it: this once - to what was asked)
        if(answer == ConsentChoice.Once || answer == ConsentChoice.Always && dpsOnce.Contains(remote.Uid))
            dpsOnceFor.Add((remote.Uid, DpsAskKey(remote, hole, bottom), bottom));
    }

    /// <summary>You've just said no to them, or ended theirs.</summary>
    internal bool DpsToldNo(string uid) => dpsDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow;

    private readonly HashSet<string> toyOnce = new();   // (said yes once: while they hold one)

    /// <summary>A pair who may use their toys on you: allowed DPS with you, or said yes to once.</summary>
    internal bool ToyOkFrom(RemotePlayer remote) =>
        DpsOkFrom(remote) || (!PassedOut.Me && toyOnce.Contains(remote.Uid) && !DpsToldNo(remote.Uid));

    internal void KeepToyOnce() {
        if(toyOnce.Count > 0) toyOnce.RemoveWhere(uid => !remotes.TryGetValue(uid, out var r) || r.Owner == 0 || (r.Toys.Toybox[0] == null && r.Toys.Toybox[1] == null));
    }

    internal void ClearToyConsent() => toyOnce.Clear();

    private const double RemoteEndHoldSeconds = 8;
    private readonly HashSet<string> remoteToyOnce = new();
    private readonly Dictionary<string, DateTime> remoteToyDenied = new();

    /// <summary>The ones you ended / said no to: kept no a while.</summary>
    internal void RemoteToyEndFor(string uid) {
        remoteToyDenied[uid] = DateTime.UtcNow.AddSeconds(RemoteEndHoldSeconds);
        remoteToyOnce.Remove(uid);
    }

    internal bool RemoteToyAccepted(string uid) {
        if(PassedOut.Me) return false;   // (passed out: none of it - RpPassOut.cs)
        if(remoteToyDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow) return false;
        return remoteToyOnce.Contains(uid) || DpsTicked(uid);
    }

    internal void ExpireRemoteToyDenials() {
        foreach(var (uid, till) in remoteToyDenied.ToList()) if(till <= DateTime.UtcNow) remoteToyDenied.Remove(uid);
    }

    internal bool RemoteToyToldNo(string uid) => !RemoteToyAccepted(uid) && remoteToyDenied.ContainsKey(uid);

    internal string RemoteToyRequest(string mine, Dictionary<string, RemoteToySide> sides) {
        // (whoever stopped asking: their "once" is used up)
        remoteToyOnce.RemoveWhere(uid => !sides.TryGetValue(uid, out var side) || side.To != mine);
        foreach(var (uid, side) in sides)
            if(side.To == mine && remotes.TryGetValue(uid, out var r) && r.Owner != 0 && !RemoteToyAccepted(uid) && !remoteToyDenied.ContainsKey(uid)) return uid;
        return string.Empty;
    }

    internal void ClearRemoteToyConsent() => remoteToyOnce.Clear();

    private readonly HashSet<string> undressOnce = new();
    private readonly Dictionary<string, DateTime> undressDenied = new();
    private (string Uid, int Slot)? undressAsking;

    internal string UndressRefusals() {
        List<string>? no = null;
        if(undressDenied.Count > 0)
            foreach(var (uid, until) in undressDenied) if(until > DateTime.UtcNow && remotes.TryGetValue(uid, out var r) && r.Owner != 0 && around.IdentOf(r.Owner) is { Length: > 0 } ident) (no ??= new()).Add($"\"{ident}\"");
        return no == null ? string.Empty : $",\"udn\":[{string.Join(',', no)}]";
    }

    private bool UndressWhitelisted(string uid) =>
        !PassedOut.Me && ConsentFor(uid, static p => p.UndressOk, static a => a.UndressOk, config.DefUndressOk);

    internal bool UndressToldNo(string uid, DateTime now) => undressDenied.TryGetValue(uid, out var until) && until > now;

    // (looking up the piece they're holding doesn't use up a yes)
    internal bool UndressAgreed(string uid, bool consume) =>
        UndressWhitelisted(uid) || (consume ? undressOnce.Remove(uid) : undressOnce.Contains(uid));

    internal void AskUndress(string uid, int slot) {
        if(undressAsking == null || undressAsking.Value.Uid == uid) undressAsking = (uid, slot);
    }

    internal void StopUndressAsk(string? uid = null) {
        if(uid == null || undressAsking?.Uid == uid) undressAsking = null;
    }

    internal void ForgetUndress(string uid) {
        StopUndressAsk(uid);
        undressOnce.Remove(uid);   // (said yes to just as it was over: that yes isn't for the next one)
    }

    internal (string Uid, int Slot)? UndressRequest() {
        if(undressAsking is { } asking && (!remotes.TryGetValue(asking.Uid, out var asker) || asker.Undress.UndressWanted == 0)) undressAsking = null;
        return undressAsking;
    }

    private string fightAsking = string.Empty;
    private double fightAskedAt;
    private readonly Dictionary<string, DateTime> fightDenied = new();

    internal bool FightAsked => fightAsking.Length > 0;
    internal bool FightToldNo(string uid) => fightDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow;

    internal void AskFight(RemotePlayer remote, double now) {
        if(!FightAsked) (fightAsking, fightAskedAt) = (remote.Uid, now);
        else if(fightAsking != remote.Uid) remote.Fight.InvitedAt = now;
    }

    internal RemotePlayer? FightInvitation(double now) {
        if(!FightAsked) return null;
        if(!remotes.TryGetValue(fightAsking, out var remote) || remote.Owner == 0 || now - fightAskedAt > 30 || !remote.Fight.In) {
            EndFightAsk();
            return null;
        }
        return remote;
    }

    internal void EndFightAsk() => fightAsking = string.Empty;

    // ---------------------------------------------------------------- an auto pair's choices, and the defaults

    internal const int OwnHands = 1, OwnLeash = 2, OwnCarry = 4, OwnKiss = 8, OwnUndress = 16, OwnDps = 32, OwnTouch = 64;

    private int DiffersFromDefaults(AutoPairPref p) {
        var c = config;
        return (p.HandsOk != c.DefHandsOk ? OwnHands : 0) | (p.LeashOk != c.DefLeashOk ? OwnLeash : 0) | (p.CarryOk != c.DefCarryOk ? OwnCarry : 0) | (p.KissOk != c.DefKissOk ? OwnKiss : 0) |
            (p.UndressOk != c.DefUndressOk ? OwnUndress : 0) | (p.DpsOk != c.DefDpsOk ? OwnDps : 0) | (p.TouchOk != c.DefTouchOk ? OwnTouch : 0);
    }

    /// <summary>(As it loads, with every save) what you haven't set for an auto pair yourself goes by the Consent tab - as it is now, not as it was
    /// when they were written down.</summary>
    internal void AutoPrefsFollow() {
        var c = config;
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
        if(pairs.Peers.TryGetValue(uid, out var peer) && peer.Ident.Length > 0) return peer.Ident;
        foreach(var (ident, pin) in config.CodePins) if(pin.Uid == uid && (DateTime.UtcNow - pin.Seen).TotalDays < pairs.PinDays) return ident;
        return string.Empty;
    }

    /// <summary>(Added by their code, an auto pair till now) what you'd set for them goes along.</summary>
    internal void TakeAutoChoices(SyncPair pair) {
        if(pairs.AutoPrefFor(KnownIdentOf(pair.Uid)) is not { } pref) return;
        var had = pairs.AutoPrefAs(pref, pair.Uid);
        (pair.HandsOk, pair.LeashOk, pair.CarryOk, pair.KissOk, pair.UndressOk, pair.DpsOk, pair.TouchOk) = (had.HandsOk, had.LeashOk, had.CarryOk, had.KissOk, had.UndressOk, had.DpsOk, had.TouchOk);
        (pair.PairEmotes, pair.AnimSync, pair.LewdOk) = (had.PairEmotes, had.AnimSync, had.LewdOk && pref.Uid == pair.Uid);
    }

    /// <summary>(Taken off the list) with another sync plugin still syncing them they're an auto pair from here on, who gets what everyone gets: what
    /// you'd refused them, and having paused them, stays.</summary>
    internal void LeaveRefusals(SyncPair pair) {
        var c = config;
        // (what you'd allowed them as an auto pair before, and have taken back since: not allowed again)
        if(pairs.AutoPrefFor(KnownIdentOf(pair.Uid)) is { } before) {
            before.HandsOk &= pair.HandsOk; before.LeashOk &= pair.LeashOk; before.CarryOk &= pair.CarryOk; before.KissOk &= pair.KissOk;
            before.UndressOk &= pair.UndressOk; before.DpsOk &= pair.DpsOk; before.TouchOk &= pair.TouchOk; before.LewdOk &= pair.LewdOk;
            if(before.PairEmotes == Settings.EmotePolicy.Allow) before.PairEmotes = pair.PairEmotes;
            if(before.AnimSync == Settings.EmotePolicy.Allow) before.AnimSync = pair.AnimSync;
        }
        var no = (!pair.HandsOk && c.DefHandsOk ? OwnHands : 0) | (!pair.LeashOk && c.DefLeashOk ? OwnLeash : 0) | (!pair.CarryOk && c.DefCarryOk ? OwnCarry : 0) | (!pair.KissOk && c.DefKissOk ? OwnKiss : 0) |
            (!pair.UndressOk && c.DefUndressOk ? OwnUndress : 0) | (!pair.DpsOk && c.DefDpsOk ? OwnDps : 0) | (!pair.TouchOk && c.DefTouchOk ? OwnTouch : 0);
        if(no == 0 && !pair.Paused && pair.PairEmotes != Settings.EmotePolicy.Deny && pair.AnimSync != Settings.EmotePolicy.Deny) return;
        if(KnownIdentOf(pair.Uid) is not { Length: > 0 } ident) return;
        var pref = pairs.AutoPrefMake(ident, pairs.ByIdent.TryGetValue(ident, out var who) && who != 0 ? around.NameOf(who) : pair.Note);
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
    internal IReadOnlySet<(nint From, nint On)> ShotRefusals => shotRefused;
    internal void ClearShotRefusals() => shotRefused = new();
    private double shotRefusedAt = -1;
    internal void UpdateShotRefused() {
        var at = clock.Elapsed.TotalSeconds;
        if(at - shotRefusedAt is >= 0 and < 0.25) return;
        shotRefusedAt = at;
        HashSet<(nint, nint)>? now = null;
        var me = SelfActor()?.Address ?? 0;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            if(me != 0 && !PairTouchAllowed(remote.Uid)) (now ??= new()).Add((remote.Owner, me));
            if(remote.Consent.TouchDenies.Count == 0) continue;
            if(me != 0 && remote.Consent.Refuses(Presence.MyIdent())) (now ??= new()).Add((me, remote.Owner));
            foreach(var other in remotes.Values)
                if(other != remote && other.Owner != 0 && around.IdentOf(other.Owner) is { Length: > 0 } theirs && remote.Consent.Refuses(theirs)) (now ??= new()).Add((other.Owner, remote.Owner));
        }
        if(now == null ? shotRefused.Count > 0 : !now.SetEquals(shotRefused)) shotRefused = now ?? new();
    }
}
