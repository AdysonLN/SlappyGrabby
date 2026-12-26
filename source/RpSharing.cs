using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

// Props between two of you: held out and taken out of the hand, a light given, a glass filled that a pair holds - and a flame that lights
// whatever it's held to. What's theirs stays theirs to say: whoever takes a thing has it from then on, on every screen the same way as with
// what's put down (a count, RpPlaced.cs); a smoke burns once its owner's screen says so; a glass is as full as its owner has it.
internal sealed partial class PropSharing(Settings config, Props props, PropHands propHands, PropDoings propDoings, PropWaits propWaits,
    PropOwners owners, Scene activity, Faces faces, Companions companions, Dictionary<string, RemotePlayer> remotes, Dictionary<string, nint> byIdent,
    Func<nint, string> NameOf, Func<nint, IEnumerable<int>> RpHandsBy, Func<string, string> RpSmokeOf) {
    internal const float RpNearThem = 3.4f;                 // (metres between two of you: further off nothing's offered)

    internal string RpFirstName(nint who) => NameOf(who).Split(' ')[0];

    // ---- who there is
    /// <summary>Somebody with the plugin, there and awake: things can be given to them.</summary>
    internal bool RpCanWith(nint who) => who != 0 && ObjectAlive(who) && !RpAwayFrom(who) && !Client.IsGPosing;

    /// <summary>Not to be handed anything now: passed out (RpPassOut.cs).</summary>
    private bool RpAwayFrom(nint who) => PassedOut.Is(who);

    /// <summary>(The scene asks) whether somebody may do that to what's another one's. What's yours: as you've set it; a pair's: as they say.</summary>
    internal bool RpAllows(long by, long whose, long id, Access op) => op switch {
        Access.PickUp => true,
        Access.Receive or Access.Feed => RpCanWith((nint)whose),
        Access.PourInto or Access.Light => props.Find(id, out var item) && (item.From.Length == 0 ? config.RpLetIn && remotes.Values.Any(r => r.Owner == (nint)by) : item.LetsIn || item.P.Placed) && !RpAwayFrom((nint)whose),
        _ => false,
    };

    /// <summary>Your pairs that stand near you, the one you're turned to first.</summary>
    internal List<RemotePlayer> RpFriends() {
        var all = new List<(RemotePlayer Of, float Far)>();
        if(SelfActor() is not { } me || !Root(me.Address, out var here, out var turned, out _)) return new();
        var ahead = Vector3.Transform(Vector3.UnitZ, turned);
        foreach(var remote in remotes.Values) {
            if(!RpCanWith(remote.Owner) || remote.Owner == me.Address || !Root(remote.Owner, out var there, out _, out _)) continue;
            var off = (there - here) with { Y = 0 };
            if(off.Length() > RpNearThem || MathF.Abs(there.Y - here.Y) > 1.6f) continue;
            all.Add((remote, off.Length() * (1.6f - .6f * Vector3.Dot(SafeNormal(off, ahead), ahead))));
        }
        all.Sort((a, b) => a.Far.CompareTo(b.Far));
        return all.ConvertAll(a => a.Of);
    }

    /// <summary>What's to be seen of a pair's, that they let you do something to.</summary>
    internal bool RpLetsMe(RpItem item) => item.From.Length > 0 && item.Key.Length > 0 && item.LetsIn && !item.Going && RpCanWith((nint)item.P.Owner);

    /// <summary>The pair you've targeted, to give something to. Off: why it can't be now. Null: nobody's targeted that has the plugin.</summary>
    internal (nint Who, string Name, string Off)? RpGiveTo() {
        var on = Targets?.Target?.Address ?? 0;
        if(on == 0) return null;
        if(companions.PairOfCopy(on) is var real and not 0) on = real;
        foreach(var remote in remotes.Values) {
            if(remote.Owner != on || on == 0) continue;
            var near = SelfActor() is { } me && Root(me.Address, out var here, out _, out _) && Root(on, out var there, out _, out _) && ((there - here) with { Y = 0 }).Length() <= RpNearThem && MathF.Abs(there.Y - here.Y) <= 1.6f;
            return (on, RpFirstName(on), !RpCanWith(on) ? "They can't take it now." : near ? string.Empty : "Step closer to them.");
        }
        return null;
    }
    /// <summary>Something of yours that can be handed over, held and not at anything.</summary>
    internal static bool RpGives(RpItem held) => held.From.Length == 0 && held.P is { Placed: false, Busy: false, Side: not null } && PropScene.Hands(held.P);
}

// What the mouse can do with a prop in either hand, and the offers beside it.
internal sealed partial class PropOffers(Settings config, Props props, PropDoings propDoings, PropSharing propSharing, PropHands propHands,
    StandingBody standing, TipsyScreen tipsyScreen, FlameDrag flame, Action mouseBusy, Action<ImDrawListPtr, string, Vector2, float, float> Image) {
    /// <summary>What you can do for one of them with what you hold: light theirs, fill their glass; hand it over, if they're who you've targeted.</summary>
    internal List<(string Name, string Tip, FontAwesomeIcon Icon, Action? Tap, Action? Hold)> RpForThem(RpItem held, int most = 3, bool gives = true) {
        var all = new List<(string, string, FontAwesomeIcon, Action?, Action?)>();
        if(held.P.Placed || held.P.Busy && props.Scene?.Burning(held.P.Id) != true || held.From.Length > 0) return all;
        foreach(var friend in propSharing.RpFriends()) {
            if(all.Count >= most) break;
            var who = friend.Owner;
            var name = propSharing.RpFirstName(who);
            if((held.P.Rig.Kind == "lighter" || PropDoings.RpBurnsNow(held.P)) && propSharing.RpTheirs(who, PropSharing.RpLightable) is { } smoke)
                all.Add(($"Light {name}'s", $"{RpName(smoke.P.Type)}, with this flame.", FontAwesomeIcon.Fire, () => propDoings.RpDo(held, Use.LightFor, smoke.P.Id), null));
            else if(PropSharing.RpPours(held.P) && propSharing.RpTheirs(who, PropSharing.RpFillable) is { } glass)
                all.Add(($"Pour for {name}", "Into the glass they hold. As long as you hold the mouse down.", FontAwesomeIcon.FillDrip, null, () => propDoings.RpDo(held, Use.Pour, glass.P.Id, fast: ImGui.GetIO().KeyShift, hold: true)));
            if(all.Count < most && gives && PropSharing.RpGives(held) && propSharing.RpGiveTo()?.Who == who)
                all.Add(($"Give to {name}", "Held out to them till they take it.", FontAwesomeIcon.HandHolding, () => propSharing.RpHandOver(held, who), null));
            if(all.Count < most && gives && PropSharing.RpFeedable(held) && propSharing.RpGiveTo()?.Who == who)
                all.Add((RpFeedWords(held.P, name), "Held to their lips. They say yes first.", RpFeedSign(held.P), () => propSharing.RpFeed(held, who), null));
        }
        return all;
    }
}

internal sealed partial class PropSharing {
    internal static bool RpLightable(RpItem item) => item.P is { Rig.Kind: "smoke", Busy: false } p && PropScene.Catches(p) && (p.Rig.Burns.Length != 3 || p.Cut);
    internal static bool RpFillable(RpItem item) => item.P is { Side: not null, Busy: false } p && PropScene.Open(p.Rig) && p.Fill < .995f;
    internal static bool RpPours(Prop p) => PropScene.PoursOut(p.Rig) && p.Fill > .001f && !p.Placed;
    internal RpItem? RpTheirs(nint who, Func<RpItem, bool> right) {
        foreach(var item in props.All) if(item.P.Owner == who && !item.P.Placed && RpLetsMe(item) && right(item)) return item;
        return null;
    }

    // ---- begun
    /// <summary>Held out to them - stepped up to first, if they're further than two arms.</summary>
    internal void RpHandOver(RpItem held, nint who) {
        propDoings.Say(string.Empty);
        if(props.Scene is not { } scene || SelfActor() is not { } me || held.P.Side is not { } with) return;
        if(!RpCanWith(who)) { propDoings.Say("They're not here."); return; }
        void Now() {
            if(!props.Has(held.P.Id) || !propHands.RpTrack(me.Address) || !propHands.RpTrack(who)) return;
            if(!scene.HoldOut(me.Address, held.P.Id, who)) { propDoings.Say(scene.Reason); return; }
            propDoings.Began(held);
        }
        if(propHands.RpTrack(me.Address) && propHands.RpTrack(who) && scene.MeetSpot(me.Address, held.P.Id, who) is { } spot) propDoings.RpUpTo(spot, RpSide(with), Now, spot); else Now();
    }

    /// <summary>(RpDo) something done to what a pair holds: up to them first. True: on the way there.</summary>
    internal bool RpUpToThem(RpItem item, Use use, long target, Action does) {
        if(use is not (Use.LightFor or Use.Pour) || props.Scene is not { } scene || SelfActor() is not { } me || item.P.Side is not { } with ||
           !scene.Props.TryGetValue(target, out var theirs) || theirs.Placed || theirs.Owner == me.Address) return false;
        if(!propHands.RpTrack(me.Address) || !propHands.RpTrack((nint)theirs.Owner)) return false;
        if((use == Use.Pour ? scene.PourReachOut(item.P.Id, target) : scene.LightReach(item.P.Id, target)) is not { } hand) return false;
        propDoings.RpUpTo(hand, RpSide(with), does, hand);
        return true;
    }

    /// <summary>A pair's smoke, lit: with the flame in a hand, or a lighter that's only there for it.</summary>
    internal void RpLightTheirs(RpItem smoke) {
        propDoings.Say(string.Empty);
        if(SelfActor() is not { } me) return;
        if(propDoings.RpHeldAs(me.Address, q => q.Rig.Kind == "lighter" && (!q.Busy || props.Scene?.Burning(q.Id) == true) || PropDoings.RpBurnsNow(q), out var flame)) { propDoings.RpDo(flame, Use.LightFor, smoke.P.Id); return; }
        foreach(var side in RpHandsBy(me.Address)) {
            if(!propDoings.FreeHand(me.Address, side)) continue;
            if(propDoings.Equip(me.Address, side, "rp_lighter", 0) is not { } lent) return;
            lent.Lent = true;
            propWaits.Models(lent.P.Id, Use.LightFor, smoke.P.Id, clock.Elapsed.TotalSeconds);
            return;
        }
        propDoings.Say("Your hands are full.");
    }

    // ---- taken
    private (long Id, int Side, double Since)? rpTaking;   // (what your hand's on its way to)
    private (string Key, int What, int N, double Till)? rpShareSay;   // (told for a moment: 0, 1 that hand of yours is on its way to it; 2 your flame's at it; -1 not now)
    private int rpShareN;
    private readonly List<long> rpCaught = new();
    private (long Lighter, double Since, bool Lit)? rpStruck;   // (a lighter that struck by itself, held to something)
    private long rpStruckLast;

    internal bool Taking => rpTaking != null;
    internal void TakenElsewhere(long id) { if(rpTaking?.Id == id) rpTaking = null; }

    /// <summary>What a pair holds out, taken: all of it. The hand first, then it's yours.</summary>
    internal void RpTakeIt(RpItem item) {
        propDoings.Say(string.Empty);
        if(props.Scene is not { } scene || SelfActor() is not { } me || rpTaking != null) return;
        if(props.CountOf(me.Address) >= RpMost) { propDoings.Say($"{RpMost} props at once at most."); return; }
        var side = RpHandAcross(item);
        if(side < 0) { propDoings.Say("Your hands are full."); return; }
        if(!propHands.RpTrack(me.Address)) return;
        propDoings.Sips.RpHandOff(me.Address, side);
        if(!scene.TakeHold(item.P.Id, me.Address, RpHand(side))) { propDoings.Say(scene.Reason); return; }
        rpTaking = (item.P.Id, side, clock.Elapsed.TotalSeconds);
        RpSayShare(item.Key, side, 1.6);
    }

    /// <summary>One out of what they hold out: a cigarette, a cigar, a beer.</summary>
    internal void RpTakeOneOf(RpItem item) {
        propDoings.Say(string.Empty);
        if(props.Scene is not { } scene || SelfActor() is not { } me) return;
        var side = RpHandAcross(item);
        if(side < 0) { propDoings.Say("Your hands are full."); return; }
        propDoings.Sips.RpHandOff(me.Address, side);
        if(propDoings.Equip(me.Address, side, RpSmokeOf(item.P.Rig.Kind == "pack" ? "rp_cigarette" : item.P.Rig.Gives), 1) is not { } one) return;
        if(!scene.TuckIn(one.P.Id, item.P.Id, 0)) { props.Remove(one.P.Id); return; }
        propWaits.Models(one.P.Id, Use.TakeFrom, item.P.Id, clock.Elapsed.TotalSeconds);
    }

    /// <summary>The hand across from theirs, if it's free; else the other. -1: neither is.</summary>
    internal int RpHandAcross(RpItem item) {
        if(SelfActor() is not { } me) return -1;
        var side = item.P.Side is { } theirs ? RpSide(theirs) : 1;
        return propDoings.FreeHand(me.Address, side) ? side : propDoings.FreeHand(me.Address, 1 - side) ? 1 - side : -1;
    }

    internal void RpNoThanks(RpItem item) {
        props.Scene?.NotNow(item.P.Id);
        RpSayShare(item.Key, -1, 1.6);
    }
    private void RpSayShare(string key, int what, double lasts) { if(key.Length > 0) rpShareSay = (key, what, ++rpShareN, clock.Elapsed.TotalSeconds + lasts); }
}

internal sealed partial class PropOwners {
    /// <summary>The very same prop in another one's hand: nothing's made anew, nothing blinks.</summary>
    internal bool RpPassOn(RpItem item, nint to, int side, RpSaid? said = null) {
        if(props.Scene is not { } scene || !propHands.RpTrack(to)) return false;
        var slot = props.FreeSlot(to);
        var (had, was) = ((nint)item.P.Owner, item.Slot);
        if(slot == 0 || !scene.PassOn(item.P.Id, to, RpHand(side))) return false;
        looseModels.LooseMoves((had, was), (to, slot));
        propHands.RpForgetEdit(item.P.Id);
        propDoings.ForgetPress(item.P.Id);
        RpStopPlacing(item.P.Id);
        propDoings.PassedOn(item);
        (item.Slot, item.Near, item.Lent, item.Going, item.PutBy, item.Left) = (slot, true, false, false, -1, 0);
        item.Way.PassedTo(item.P.Side);
        (item.Passed, item.SwellFrom, item.Resize) = (item.Shown, item.P.Size, true);
        Passed?.Invoke(item, said);
        item.Refused = null;
        return true;
    }

    /// <summary>Which pairs say they have it.</summary>
    internal HashSet<string> RpWhoSays(string key) => remotes.Values.Where(r => r.Props.RpProps.Exists(s => s.Key == key)).Select(r => r.Uid).ToHashSet();

    private const int RpRefusals = 5;                      // (a pair's claims on one thing: after so many it's theirs)

    /// <summary>A higher count for what's in your hand, from somebody it isn't held out to: refused. Yours goes above it, so that every
    /// screen leaves it with you. (Equal counts, both at once: whose it is goes by the host, on all screens alike.) Somebody who keeps saying
    /// so gets it in the end: they may be keeping what you took, and have been away when you did - StillSay doesn't know that any more.</summary>
    private void RpKeepInHand(RpItem item) {
        // (you took it from them: theirs is them keeping it. Refused in turn, the counts would climb for ever)
        if(item.StillSay is { } had) { had.IntersectWith(RpWhoSays(item.Key)); if(had.Count == 0) item.StillSay = null; }
        if(config.RpLetIn || item.P.Placed || item.Key.Length == 0) return;
        var to = props.Scene?.OutFor(item.P.Id)?.To;
        var given = false;
        foreach(var remote in remotes.Values) if(remote.Owner == to) foreach(var said in remote.Props.RpProps) given |= said.Key == item.Key && RpNewer((said.Touched, said.Host), (item.Touched, item.Host));
        var above = item.Touched;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == to || item.StillSay?.Contains(remote.Uid) == true || item.Refused?.GetValueOrDefault(remote.Uid) >= RpRefusals) continue;
            for(var i = remote.Props.RpProps.Count - 1; i >= 0; i--) {
                var said = remote.Props.RpProps[i];
                if(said.Key != item.Key || said.Touched <= item.Touched) continue;
                // (taken by the one it's held out to in the same moment: theirs, and theirs to refuse this)
                if(given) { remote.Props.RpProps.RemoveAt(i); continue; }
                above = Math.Max(above, said.Touched);
                (item.Refused ??= new())[remote.Uid] = item.Refused.GetValueOrDefault(remote.Uid) + 1;
            }
        }
        if(above > item.Touched) RpCountAbove(item, above);
    }

    /// <summary>(Before anything of theirs is looked at) something you have, or somebody else has, that's in a pair's hand now: over to that.</summary>
    private void RpPassedOn() {
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || remote.Props.RpProps.Count == 0 || !ObjectAlive(remote.Owner)) continue;
            foreach(var said in remote.Props.RpProps) {
                if(said.Key.Length == 0 || said.Side is not (0 or 1) || rpTheirs.ContainsKey((remote.Uid, said.Number))) continue;
                RpItem? item = null;
                foreach(var one in props.All) if(one.Key == said.Key && !one.Going) { item = one; break; }
                if(item == null || item.From == remote.Uid || item.P.Type != said.Type || !item.Shown || !RpNewer((said.Touched, said.Host), (item.Touched, item.Host)) || !RpStill(said.Key, said.Touched, said.Host)) continue;
                if(props.Held(remote.Owner, said.Side) != null || !RpPassOn(item, remote.Owner, said.Side, said)) continue;
                item.BelongsTo(remote.Uid, said.Number);
                (item.Touched, item.Host) = (said.Touched, said.Host);
                propHands.RpEditFrom(item.P.Id, said.Edit);
                rpTheirs[(remote.Uid, said.Number)] = item;
                TakenElsewhere?.Invoke(item.P.Id);
            }
        }
    }
}

internal sealed partial class PropSharing {
    // ---- told, and heard
    /// <summary>,"rph":[what it's called, 0/1 a hand on its way to it, 2 a flame of mine at it, -1 not now, which time] - for as long as it matters.</summary>
    internal string RpSharingSays() => rpShareSay is { } say && clock.Elapsed.TotalSeconds < say.Till ? $",\"rph\":[\"{say.Key}\",{say.What},{say.N}]" : string.Empty;

    internal static void RpSharingHears(RemotePlayer remote, JsonElement d) {
        remote.Props.RpShares = null;
        if(!d.TryGetProperty("rph", out var one) || one.ValueKind != JsonValueKind.Array || one.GetArrayLength() < 3 || one[0].ValueKind != JsonValueKind.String || one[0].GetString() is not { Length: > 0 and < 24 } key) return;
        if(one[1].NumInt32(out var what) && one[2].NumInt32(out var n) && what is >= -1 and <= 3) remote.Props.RpShares = (key, what, n);
    }

    /// <summary>Whom something's done with - known to the scene from then on.</summary>
    internal nint RpWhoIs(string ident, Use use) => use is Use.HandOver or Use.LightFor or Use.Feed && ident.Length > 0 && byIdent.TryGetValue(ident, out var who) && who != 0 && propHands.RpTrack(who) ? who : 0;

    /// <summary>(The UI, every frame.)</summary>
    internal void RpSharingStep(float dt) {
        if(props.Scene is not { } scene || SelfActor() is not { } me) { (rpTaking, rpShareSay) = (null, null); rpCaught.Clear(); return; }
        var now = clock.Elapsed.TotalSeconds;
        // what's caught fire, held to one: its owner's screen says so to all the others
        foreach(var id in rpCaught.ToArray()) if(props.Find(id, out var lit) && lit.From.Length == 0 && scene.CatchFire(lit.P.Owner, id)) propDoings.Began(lit);
        rpCaught.Clear();
        RpFlameNear(scene, me.Address, now);
        RpFedStep(scene, me.Address);
        // a pair's hand on its way to something that's held out - or: not now
        foreach(var remote in remotes.Values) {
            if(remote.Props.RpShares is not { } says) { remote.Props.RpSharesAt = 0; continue; }
            if(!RpCanWith(remote.Owner) || owners.RpByKey(says.Key) is not (not 0 and var id)) continue;
            if(says.What == 2) {
                // (their flame at yours: seen there a little before it's seen here)
                if(remote.Props.RpSharesSeen == says.N) continue;
                remote.Props.RpSharesSeen = says.N;
                if(config.RpLetIn && props.Find(id, out var burns) && burns.From.Length == 0 && PropScene.Catches(burns.P) && (burns.P.Rig.Kind != "smoke" || RpLightable(burns)) &&
                   props.All.Any(i => i.P.Owner == remote.Owner && !i.P.Placed && Vector3.Distance(i.DrawnAt, burns.DrawnAt) < .6f)) rpCaught.Add(id);
            } else if(says.What == 3) {
                // (yes, please: here as well as over there)
                if(remote.Props.RpSharesSeen != says.N && scene.TakesIt(id, remote.Owner)) remote.Props.RpSharesSeen = says.N;
            } else if(says.What >= 0) {
                if(remote.Props.RpSharesSeen == says.N && remote.Props.RpSharesAt == 0) continue;
                if(!propHands.RpTrack(remote.Owner)) continue;
                // (held out here a moment later than there: tried till it is)
                if(scene.TakeHold(id, remote.Owner, RpHand(says.What))) (remote.Props.RpSharesSeen, remote.Props.RpSharesAt) = (says.N, 0); else remote.Props.RpSharesAt = now;
            } else if(remote.Props.RpSharesSeen != says.N) {
                remote.Props.RpSharesSeen = says.N;
                var had = scene.Fed(id) is { Yes: true };
                if(scene.NotNow(id) && props.Find(id, out var mine) && mine.From.Length == 0) propDoings.Say($"{RpFirstName(remote.Owner)}: {(had ? "that's enough." : "no, thanks.")}");
            }
        }
        // (they've changed their mind on the way: the hand back)
        foreach(var item in props.All) if(item.P.Busy && scene.TakenFor(item.P.Id) > 2.2f && rpTaking?.Id != item.P.Id) scene.LetBe(item.P.Id);
        // yours: there, and it's in your hand
        if(rpTaking is { } take) {
            if(!props.Find(take.Id, out var item) || scene.TakenFor(take.Id) < 0 && now - take.Since > .1) rpTaking = null;
            else if(scene.TakenFor(take.Id) >= PropScene.HasAt) {
                rpTaking = null;
                if(!owners.RpPassOn(item, me.Address, take.Side)) { scene.LetBe(take.Id); propDoings.Say("That didn't work."); return; }
                item.StillSay = owners.RpWhoSays(item.Key);
                item.BelongsTo(string.Empty, 0);
                owners.RpCountAbove(item, item.Touched);
                owners.RpNote(item.Key, (item.Touched, item.Host));
                // (as you hold one)
                if(item.P.Rig.Kind == "drink") scene.SetPose(me.Address, item.P.Id, config.RpPoses?.GetValueOrDefault(item.P.Type) ?? 0);
                if(item.P.Rig.Kind == "smoke") { scene.SetPose(me.Address, item.P.Id, config.RpPoses != null && config.RpPoses.TryGetValue(item.P.Type, out var posed) ? posed : RpPoseFirst); scene.SetLips(me.Address, item.P.Id, config.RpLipAt); }
                if(item.P.Rig.Kind == "sweet") scene.SetLips(me.Address, item.P.Id, config.RpLollyAt);
            }
        }
    }

    /// <summary>(In the scene's tick) something's been held in a flame long enough. Yours: alight. A pair's, your flame: they're told.</summary>
    internal void RpCaught(Prop what, Prop by) {
        if(!props.Find(what.Id, out var item)) return;
        if(item.From.Length == 0) { if(!rpCaught.Contains(what.Id)) rpCaught.Add(what.Id); }
        else if(props.Find(by.Id, out var flame) && flame.From.Length == 0 && (rpShareSay is not { What: 2 } said || said.Key != item.Key || clock.Elapsed.TotalSeconds > said.Till)) RpSayShare(item.Key, 2, 1.2);
    }

    // ---- a lighter held to something: it strikes by itself, and shuts again once that burns
    private void RpFlameNear(PropScene scene, nint me, double now) {
        const float near = .085f, off = .15f;
        float To(Prop p) {
            var from = p.World(PropScene.TipOf(p));
            if(p.Seen is { } seen) from = EffectCues.Socket(p.Rig, seen.At, seen.Turn, p.Size, PropScene.TipOf(p));
            var best = float.MaxValue;
            foreach(var one in props.All) {
                if(one.P == p || one.P.Busy || !PropScene.Catches(one.P) || one.P.Rig.Kind == "smoke" && !RpLightable(one) || one.From.Length > 0 && !one.LetsIn) continue;
                var at = one.P.Seen is { } s ? EffectCues.Socket(one.P.Rig, s.At, s.Turn, one.P.Size, PropScene.CatchAt(one.P)) : one.P.World(PropScene.CatchAt(one.P));
                best = MathF.Min(best, Vector3.Distance(from, at) / MathF.Max(p.Size, .3f));
            }
            return best;
        }
        if(rpStruck is { } struck) {
            if(!props.Find(struck.Lighter, out var lighter) || !scene.Burning(struck.Lighter)) rpStruck = null;
            else if(To(lighter.P) > (struck.Lit ? near : off)) {
                // (lit, or taken away again: a moment, and shut)
                if(!struck.Lit) rpStruck = struck with { Lit = true, Since = now };
                else if(now - struck.Since > .45) { rpStruck = null; scene.Stop(me, struck.Lighter); }
            } else if(now - struck.Since > 8) { rpStruck = null; scene.Stop(me, struck.Lighter); }
            return;
        }
        for(var side = 0; side < 2; side++) {
            if(props.Has(me, side) is not { P: { Rig.Kind: "lighter", Busy: false } } held) continue;
            var far = To(held.P);
            // (once by itself, till it's been taken away from there)
            if(rpStruckLast == held.P.Id) { if(far > off) rpStruckLast = 0; continue; }
            if(far > near) continue;
            propDoings.RpDo(held, Use.Flick);
            if(scene.Burning(held.P.Id)) (rpStruck, rpStruckLast) = ((held.P.Id, now, false), held.P.Id);
            return;
        }
    }
}

// A lighter or a match drawn away from where it's held. The hand follows it even on the way back.
internal sealed class FlameDrag {
    internal (long Id, int Side, Vector3 Move, bool Goes)? Current { get; private set; }

    /// <summary>(RpEditOf) that much further than you've it held.</summary>
    internal Vector3 RpDraggedBy(RpItem item) => Current is { } d && d.Id == item.P.Id ? d.Move : Vector3.Zero;

    internal void Start(long id, int side) => Current = (id, side, Vector3.Zero, false);
    internal void Stop() => Current = null;

    internal void Back(float dt) {
        if(Current is not { } drag) return;
        var left = drag.Move * MathF.Exp(-dt * 7);
        Current = left.Length() < .004f ? null : drag with { Move = left, Goes = true };
    }

    internal void Move(Vector3 step, float dt) {
        if(Current is not { } drag) return;
        var move = drag.Move + step * (1 - MathF.Exp(-dt * 9));
        if(move.Length() > 1.4f) move = Vector3.Normalize(move) * 1.4f;
        Current = drag with { Move = move };
    }
}

internal sealed partial class PropOffers {
    private Vector2 rpDragFrom;
    private long rpDragPressed;

    private void RpDragStep(Vector3 camera, Vector3 way, float dt) {
        if(flame.Current is not { } drag) return;
        if(!props.Find(drag.Id, out var item) || SelfActor() is not { } me || item.P.Owner != me.Address || item.P.Side is not { } hand || RpSide(hand) != drag.Side ||
           propHands.RpArmOf(me.Address, drag.Side) is not { } arm) { flame.Stop(); return; }
        if(drag.Goes || !ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
            flame.Back(dt);
            return;
        }
        ImGui.SetNextFrameWantCaptureMouse(true);
        mouseBusy();
        // (in the plane it was in; a flame, a smoke near something it lights: just there)
        var facing = SafeNormal(item.DrawnAt - camera, way);
        var along = Vector3.Dot(way, facing);
        if(along < .1f) return;
        var spot = camera + way * (Vector3.Dot(item.DrawnAt - camera, facing) / along);
        var tip = EffectCues.Socket(item.P.Rig, item.DrawnAt, item.DrawnTurn, item.P.Size, PropScene.TipOf(item.P));
        if(item.P.Rig.Kind is "lighter" or "match" or "smoke" && RpDragTo(item, spot + (tip - item.DrawnAt)) is { } end) spot = end - Vector3.UnitY * (.016f * item.P.Size) - (tip - item.DrawnAt);
        var scale = MathF.Max(arm.Length * arm.WorldScale, .05f);
        var step = Vector3.Transform(spot - item.DrawnAt, Quaternion.Inverse(arm.FrameWorld)) / scale;
        flame.Move(step, dt);
        // (further than the arm goes: you with it)
        standing.Reaches(me.Address, drag.Side, spot + SafeNormal(arm.ShoulderWorld - spot, Vector3.UnitY) * (.15f * scale));
    }

    /// <summary>What burns, near enough to where the mouse has the flame.</summary>
    private Vector3? RpDragTo(RpItem held, Vector3 at) {
        if(!GameGui.WorldToScreen(at, out var here)) return null;
        Vector3? best = null;
        var near = 46 * UiScale;
        foreach(var one in props.All) {
            if(one == held || one.P.Busy || held.P.Rig.Kind == "smoke" != (one.P.Rig.Kind == "smoke" && held.P.Lit) && held.P.Rig.Kind == "smoke" || !PropScene.Catches(one.P) || one.P.Rig.Kind == "smoke" && !PropSharing.RpLightable(one) || one.From.Length > 0 && !one.LetsIn) continue;
            var end = EffectCues.Socket(one.P.Rig, one.DrawnAt, one.DrawnTurn, one.P.Size, PropScene.CatchAt(one.P));
            if(Vector3.Distance(end, at) > .75f || !GameGui.WorldToScreen(end, out var there) || Vector2.Distance(here, there) is var far && far > near) continue;
            (near, best) = (far, end);
        }
        return best;
    }

    // ---- what the mouse is on: something of theirs, something in your own hand
    /// <summary>(Drawing) True: it's on one, or has one.</summary>
    internal bool RpTheirsHover(bool placing, bool pressed, bool windowOpen) {
        if(props.Scene is not { } scene || placing || !config.Enabled || GameGui.GameUiHidden || Client.IsGPosing || SelfActor() is not { } me || Conditions[ConditionFlag.InCombat] || props.Count == 0 ||
           !Root(me.Address, out var rootAt, out _, out _) || !CameraPosition(out var camera)) { flame.Stop(); rpDragPressed = 0; return false; }
        var io = ImGui.GetIO();
        var mouse = tipsyScreen.Mouse(io.MousePos);
        if(!GameGui.ScreenToWorld(mouse, out var seen, 30f)) seen = camera + Vector3.UnitZ;
        var way = SafeNormal(seen - camera, Vector3.UnitZ);
        if(flame.Current != null) { RpDragStep(camera, way, Math.Clamp(lastDt, .0005f, .1f)); if(flame.Current is { Goes: false }) return true; }
        if(ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) || pressed || propDoings.Pressing) { rpDragPressed = 0; return false; }
        var all = new List<RpItem>();
        foreach(var item in props.All) {
            if(item.P.Placed || !item.Shown || item.Hidden || item.Going || item.P.Pack != null || item.P.Rig.Box.Length != 6 || Vector3.Distance(item.DrawnAt, rootAt) > PropSharing.RpNearThem + 1) continue;
            if(item.From.Length == 0 ? RpHoldsTo(item, windowOpen) && (item.P.Side != null && !item.P.Busy && PropScene.Hands(item.P) || scene.Burning(item.P.Id)) || scene.Fed(item.P.Id) != null : RpTheirsDoes(item, me.Address) != null) all.Add(item);
        }
        if(all.Count == 0) { rpDragPressed = 0; return false; }
        var boxes = all.Select(i => new RpPlacedPick.Box(i.DrawnAt - Vector3.Transform(i.P.Rig.Anchor * i.P.Size, i.DrawnTurn), i.DrawnTurn,
            new Vector3(i.P.Rig.Box[0], i.P.Rig.Box[1], i.P.Rig.Box[2]) * i.P.Size, new Vector3(i.P.Rig.Box[3], i.P.Rig.Box[4], i.P.Rig.Box[5]) * i.P.Size)).ToArray();
        var on = RpPlacedPick.On(camera, way, .82f / MathF.Max(ImGui.GetMainViewport().Size.Y, 1), boxes);
        if(on < 0) { if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) rpDragPressed = 0; if(rpDragPressed == 0) return false; }
        var here = on >= 0 ? all[on] : null;
        mouseBusy();
        ImGui.SetNextFrameWantCaptureMouse(true);
        if(here is { From.Length: 0 } && rpDragPressed == 0 && scene.Fed(here.P.Id) != null) { RpFedHover(here); return true; }
        // (your own flame: taken hold of, and off with it)
        if(rpDragPressed != 0 || here is { From.Length: 0 }) {
            if(rpDragPressed == 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) (rpDragPressed, rpDragFrom) = (here!.P.Id, io.MousePos);
            if(rpDragPressed != 0 && ImGui.IsMouseDown(ImGuiMouseButton.Left) && Vector2.Distance(io.MousePos, rpDragFrom) > 6 * UiScale && props.Find(rpDragPressed, out var own) && own.P.Side is { } with) { flame.Start(rpDragPressed, RpSide(with)); rpDragPressed = 0; return true; }
            if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) rpDragPressed = 0;
            if(here != null) PluginTip.Show(RpName(here.P.Type), null, ("Hold it to something", "LMB + drag"));
            return true;
        }
        if(here == null || RpTheirsDoes(here, me.Address) is not { } does) return true;
        PluginTip.Show(does.Title, does.Off.Length > 0 ? does.Off : null, does.Keys);
        if(does.Off.Length > 0) return true;
        if(ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { if(io.KeyShift && does.Other != null) does.Other(); else does.Tap(); }
        else if(ImGui.IsMouseClicked(ImGuiMouseButton.Right)) does.No?.Invoke();
        return true;
    }

    /// <summary>One the mouse takes hold of where it is: a flame - and never while the window's open, that's when a hand's moved about.</summary>
    private static bool RpHoldsTo(RpItem item, bool windowOpen) => item.P.Rig.Kind is "lighter" or "match" && !windowOpen;

    private readonly record struct RpTheirsAct(string Title, string Off, (string, string)[] Keys, Action Tap, Action? Other = null, Action? No = null);

    /// <summary>What a click on something a pair holds does. Null: nothing.</summary>
    private RpTheirsAct? RpTheirsDoes(RpItem item, nint me) {
        if(props.Scene is not { } scene || !propSharing.RpCanWith((nint)item.P.Owner)) return null;
        if(RpFedAct(item, me) is { } fed) return fed;
        var name = RpName(item.P.Type);
        // (held out to you)
        if(scene.OutFor(item.P.Id) is { } offer) {
            if(offer.To != me || offer.By != null || propSharing.Taking) return null;
            var full = propSharing.RpHandAcross(item) < 0 ? "Your hands are full." : string.Empty;
            return PropScene.GivesOne(item.P)
                ? new(name, full, new[] { ("Take one", "LMB"), ("Take all of it", "Shift + LMB"), ("No, thanks", "RMB") }, () => propSharing.RpTakeOneOf(item), () => propSharing.RpTakeIt(item), () => propSharing.RpNoThanks(item))
                : new(name, full, new[] { ("Take it", "LMB"), ("No, thanks", "RMB") }, () => propSharing.RpTakeIt(item), null, () => propSharing.RpNoThanks(item));
        }
        if(!propSharing.RpLetsMe(item) || item.P.Busy) return null;
        if(PropSharing.RpLightable(item) && propDoings.RpHeldAs(me, q => q.Rig.Kind == "lighter" && (!q.Busy || scene.Burning(q.Id)) || PropDoings.RpBurnsNow(q), out _)) return new(name, string.Empty, new[] { ("Light it", "LMB") }, () => propSharing.RpLightTheirs(item));
        if(PropSharing.RpFillable(item) && propDoings.RpHeldAs(me, q => PropSharing.RpPours(q) && !q.Busy, out var bottle)) return new($"{name}, {item.P.Fill * 100:0}%", string.Empty, new[] { ("Pour into it", "Hold LMB") }, () => propDoings.RpDo(bottle, Use.Pour, item.P.Id, fast: ImGui.GetIO().KeyShift, hold: true));
        return null;
    }

    // ---- held out to you: something to click where it is
    private readonly Dictionary<long, float> rpOffers = new();
    private readonly HashSet<long> rpAsksLips = new();     // (which of them are held to your lips, not out to your hand)

    internal void ForgetOffer(long id) { rpOffers.Remove(id); rpAsksLips.Remove(id); }

    /// <summary>(The UI, every frame.)</summary>
    internal void DrawRpOffers() {
        if(props.Scene is not { } scene || !config.Enabled || GameGui.GameUiHidden || SelfActor() is not { } me || props.Count == 0) { rpOffers.Clear(); return; }
        var k = UiScale * BubbleUsual * Math.Clamp(config.RpBubbleScale, BubbleLeast, BubbleMost);
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f);
        foreach(var item in props.All.ToArray()) {
            var lips = item.From.Length > 0 && item.Shown && scene.Fed(item.P.Id) is { } fed && fed.To == me.Address && !fed.Yes;
            var out_ = lips || item.From.Length > 0 && item.Shown && scene.OutFor(item.P.Id) is { } offer && offer.To == me.Address && offer.By == null && !propSharing.Taking;
            if(lips) rpAsksLips.Add(item.P.Id); else if(out_) rpAsksLips.Remove(item.P.Id);
            lips = rpAsksLips.Contains(item.P.Id);         // (what it was asked as, while it fades)
            var much = rpOffers.GetValueOrDefault(item.P.Id);
            much += ((out_ ? 1 : 0) - much) * (1 - MathF.Exp(-dt * 11));
            if(much < .02f) { ForgetOffer(item.P.Id); continue; }
            rpOffers[item.P.Id] = much;
            if(!GameGui.WorldToScreen(item.DrawnAt + Vector3.UnitY * (.16f * item.P.Size), out var at)) continue;
            at -= new Vector2(0, BubbleSmall * .62f * k);
            var size = BubbleSmall * k * 1.25f;
            var full = !lips && propSharing.RpHandAcross(item) < 0;
            var one = !lips && PropScene.GivesOne(item.P);
            var takes = lips ? item.P.Rig.Kind == "drink" ? "Drink" : "Take a puff" : one ? "Take one" : "Take it";
            ImGui.SetNextWindowPos(at - new Vector2(size * 1.6f), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(size * 3.2f), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            var over = Vector2.Distance(ImGui.GetMousePos(), at) < size * .5f;
            var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;
            if(!over) flags |= ImGuiWindowFlags.NoInputs;
            if(ImGui.Begin($"##rpoffer{item.P.Id}", flags)) {
                var draw = ImGui.GetWindowDrawList();
                var beat = 1 + .06f * MathF.Max(0, MathF.Sin((float)clock.Elapsed.TotalSeconds * 4.2f));
                Image(draw, "heart_base", at, size * (over ? 1.12f : beat) * (.5f + .5f * much), much * (full ? .5f : 1));
                BubbleIcon(draw, at, lips ? RpFeedSign(item.P) : FontAwesomeIcon.HandHolding, new(1, 1, 1, much * (full ? .5f : 1)), size * .46f);
                BubbleWords(full ? "Your hands are full" : takes, at + new Vector2(0, -size * .78f), 13 * k, 1, much);
                if(over && out_) {
                    PluginTip.Show($"{propSharing.RpFirstName((nint)item.P.Owner)} {(lips ? "holds it to your lips" : "hands you")}: {RpName(item.P.Type).ToLowerInvariant()}", null, one ? new[] { ("Take one", "LMB"), ("Take all of it", "Shift + LMB"), ("No, thanks", "RMB") } : new[] { (takes, "LMB"), ("No, thanks", "RMB") });
                    if(!full && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { if(lips) propSharing.RpYesPlease(item); else if(one && !ImGui.GetIO().KeyShift) propSharing.RpTakeOneOf(item); else propSharing.RpTakeIt(item); }
                    else if(ImGui.IsMouseClicked(ImGuiMouseButton.Right)) propSharing.RpNoThanks(item);
                }
            }
            ImGui.End();
            ImGui.PopStyleVar(2);
        }
    }

    /// <summary>The little bubble by what you hold, a friend being near: what you'd do for them with it.</summary>
    internal (BubbleButton Button, PropBubble Of)? BubbleWithThem(List<PropBubble> bubbles) {
        foreach(var b in bubbles) {
            if(b.Gone >= 0 || b.Item.P.Placed || b.Item.P.Side == null) continue;
            var all = RpForThem(b.Item, 1, false);
            if(all.Count == 0) continue;
            var (name, _, icon, tap, hold) = all[0];
            return (new(name, icon, icon == FontAwesomeIcon.Fire ? "heart_base" : icon == FontAwesomeIcon.FillDrip ? "clean_base" : "cum_base", Tap: tap, Hold: hold, With: true), b);
        }
        return null;
    }
}
