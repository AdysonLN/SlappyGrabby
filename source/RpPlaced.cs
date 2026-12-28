using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>Generates unique sync keys and a per-session host tie-breaker ID for shared RP props.</summary>
internal sealed class PropKeys {
    internal const int RpNumbersUnder = 1_000_000;          // (a prop with a number from here on isn't taken in - by older plugins neither)
    internal int Host { get; } = Random.Shared.Next(1, 999_000);   // (who touched it last, for this: a number of the day, nobody's code)
    internal static string RpNewKey() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5));
}

// Props put down, for you and your pairs to use: hovered, they light up; a click takes one, a drag slides it along, with a bottle in
// hand it's poured into. Whoever touched one last has it: it's theirs to tell the others of, and goes when they do. Nobody's asked and
// nothing's waited for - two at once are told apart by a count every screen compares the same way.
internal sealed partial class PropOwners(IPropConsent consent, PropKeys keys, Props props, PropHands propHands, PropDoings propDoings,
    LooseModels looseModels, Dictionary<string, RemotePlayer> remotes, PlacedProps placedProps, Func<nint, string> pairNames) {
    private readonly Dictionary<string, (int Touched, int Host)> rpNewest = new();   // (what each was last heard to be at - gone ones too: a late word brings none back)

    internal event Action<long>? TakenElsewhere;
    internal event Action<RpItem, RpSaid?>? Passed;

    private static bool RpNewer((int Touched, int Host) a, (int Touched, int Host) b) => a.Touched != b.Touched ? a.Touched > b.Touched : a.Host < b.Host;

    /// <summary>Touched by you: one above that count. One nobody could read any more (RpSync.cs) isn't given: it has a new name then, and starts anew.</summary>
    internal void RpCountAbove(RpItem item, int count) {
        (item.Touched, item.Host) = (count + 1, keys.Host);
        if(item.Touched >= PropKeys.RpNumbersUnder) (item.Key, item.Touched, item.StillSay, item.Refused) = (PropKeys.RpNewKey(), 0, null, null);
    }

    internal void RpNote(string key, (int Touched, int Host) at) {
        if(key.Length == 0) return;
        if(rpNewest.Count > 4000) rpNewest.Clear();
        if(!rpNewest.TryGetValue(key, out var had) || RpNewer(at, had)) rpNewest[key] = at;
    }

    /// <summary>Whether this is where it is now - not what someone still says who's had it since.</summary>
    internal bool RpStill(string key, int touched, int host) => key.Length == 0 || !rpNewest.TryGetValue(key, out var newest) || !RpNewer(newest, (touched, host));

    /// <summary>(Before the pairs' are looked at) who has what: anything of yours someone's taken since is theirs now.</summary>
    internal void RpWhoseIsIt() {
        foreach(var item in props.All) if(item.From.Length == 0) {
            RpKeepInHand(item);
            RpNote(item.Key, (item.Touched, item.Host));
        }
        foreach(var remote in remotes.Values) foreach(var said in remote.Props.RpProps) RpNote(said.Key, (said.Touched, said.Host));
        RpPassedOn();
        foreach(var item in props.All.Where(i => i.From.Length == 0 && !RpStill(i.Key, i.Touched, i.Host)).ToArray()) {
            // (a card table I've only minded: whoever put it up has it again)
            if(item.Whose.Minds.Length > 0) { item.Whose.Unminded(); continue; }
            // (a hoop, a board, a table of yours: an older version still takes it for its own as it's dragged there. Yours again)
            if(PropScene.Fixture(item.P.Rig.Kind) && rpNewest.TryGetValue(item.Key, out var newest)) { RpCountAbove(item, newest.Touched); RpNote(item.Key, (item.Touched, item.Host)); continue; }
            // (there with them, from where it was: no two of it for a moment)
            propDoings.ForgetPress(item.P.Id);
            props.Remove(item.P.Id);
        }
    }

    /// <summary>Touched by you: yours from now on, where it is.</summary>
    internal bool RpAdopt(RpItem item) {
        if(SelfActor() is not { } me || props.Scene is not { } scene) return false;
        if(GameList.NotYours(item)) { propDoings.Say($"Only {Pairs.FirstName(pairNames((nint)item.P.Owner))} can do that: it's theirs."); return false; }
        if(item.From.Length == 0) { RpCountAbove(item, item.Touched); RpNote(item.Key, (item.Touched, item.Host)); return true; }
        if(item.Key.Length == 0) { propDoings.Say("That one's not to be shared."); return false; }
        if(props.CountOf(me.Address) >= RpMost) { propDoings.Say($"{RpMost} props at once at most."); return false; }
        var slot = props.FreeSlot(me.Address);
        if(slot == 0 || !propHands.RpTrack(me.Address) || !scene.Adopt(item.P.Id, me.Address)) return false;
        propHands.RpForgetEdit(item.P.Id);
        item.StillSay = RpWhoSays(item.Key);
        item.Whose.Is(string.Empty, 0);
        (item.Slot, item.Near) = (slot, true);
        RpCountAbove(item, item.Touched);
        RpNote(item.Key, (item.Touched, item.Host));
        return true;
    }
}

internal sealed partial class PropDoings {
    internal void RpTakeUp(RpItem item, int side, bool asGripped = false) {
        // (your hand's on it already: that one)
        if(!asGripped && Sips.RpBarAt(item.P.Id) is { Resting: true }) { Sips.RpBarTake(item); return; }
        if(SelfActor() is not { } me || props.Scene is not { } scene) return;
        if(!FreeHand(me.Address, side)) { Say("Your hands are full."); return; }
        if(!placed.Adopt(item)) return;
        if(!asGripped || item.P.Rig.Kind == "drink" && item.P.Pose > 0) item.P.AsGripped = null;
        Say(scene.PickUp(me.Address, item.P.Id, RpHand(side)) ? string.Empty : scene.Reason);
        item.Resize = !asGripped;
    }

    /// <summary>The free hand nearer to it - one that's on something only if the other can't. -1: none.</summary>
    internal int RpHandFor(nint me, Vector3 at) {
        var best = -1;
        var near = float.MaxValue;
        bool Rests(int side) => surfaces.Leans.Rests(me, side);
        for(var side = 0; side < 2; side++) {
            if(!FreeHand(me, side) || Rests(side) && !Rests(1 - side) && FreeHand(me, 1 - side)) continue;
            var from = propHands.RpArmOf(me, side) is { } arm && arm.Length > .01f && Root(me, out var rootAt, out var rootTurn, out var rootScale) ? rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn)
                : Root(me, out rootAt, out rootTurn, out _) ? rootAt + Vector3.Transform(new Vector3(side == 0 ? .2f : -.2f, 1.2f, 0), rootTurn) : at;
            var far = Vector3.Distance(from, at);
            if(far < near) (near, best) = (far, side);
        }
        return best;
    }
}

/// <summary>Tracks prop placement, sliding, distance timeouts, and rest expiry for props set down in the world.</summary>
internal sealed class PlacedProps(Props props, Func<long> lifted, Func<long, bool> moving) {
    private const float RpPlacedWithin = 60, RpPlacedGrace = 15;     // (metres from whose it is, seconds: further, longer, and it's gone)
    internal const float RpPlacedFar = 2 * RpPlacedWithin;            // (...at once)
    internal const float RpSetUpFar = 12;
    private readonly Dictionary<long, float> left = new();   // (seconds away, only for those out of reach)
    private long rpPlacing;                     // (the one being put down: the next click's where)
    private float rpPlaceYaw;
    private long rpSliding;

    internal bool AnyPlaced { get { foreach(var item in props.All) if(item.P.Placed) return true; return false; } }
    internal bool IsPlacing => rpPlacing != 0;
    internal bool Placing(long id) => rpPlacing == id;
    internal void StartPlacing(long id) => (rpPlacing, rpPlaceYaw) = (id, 0);
    internal void TogglePlacing(long id) => StartPlacing(Placing(id) ? 0 : id);
    internal void StopPlacing(long? id = null) { if(id == null || rpPlacing == id) rpPlacing = 0; }
    internal void Forget(long id) { StopPlacing(id); left.Remove(id); }
    internal Prop? PuttingDown(PropScene scene) => scene.Props.GetValueOrDefault(rpPlacing);
    internal float TurnBy(float radians) => rpPlaceYaw += radians;

    internal bool Lifting => lifted() != 0;
    internal bool IsSliding => rpSliding != 0;
    internal bool Sliding(long id) => rpSliding == id;
    internal RpItem? Slid => props.Find(rpSliding, out var item) ? item : null;
    internal void StartSliding(RpItem item) => rpSliding = item.P.Id;
    internal void StopSliding() => rpSliding = 0;

    /// <summary>(The UI, every frame) yours that you've walked away from.</summary>
    internal void RpPlacedLeft(float dt) {
        if(SelfActor() is not { } me || !Root(me.Address, out var here, out _, out _)) return;
        using var lent = Spare.List(out List<RpItem> mine);
        foreach(var item in props.All) if(item.From.Length == 0 && item.P.Placed) mine.Add(item);
        foreach(var item in mine) {
            if(item.Test) continue;
            var id = item.P.Id;
            var (flew, thrown) = props.Flights.Status(id);
            if(thrown && RpLeftLying(item)) { props.Remove(id); continue; }
            var far = Vector3.Distance(here, item.P.PutAt);
            var within = flew ? PropRoom.FlewSeen : RpPlacedWithin;
            var was = left.GetValueOrDefault(id);
            var seconds = far > (was > 0 ? within - 2 : within) ? was + dt : 0;
            if(seconds > RpPlacedGrace || far > RpPlacedFar) props.Remove(id);
            else if(seconds > 0) left[id] = seconds;
            else if(was > 0) left.Remove(id);
        }
    }

    private const double RpLiesFor = 15;                    // (seconds)
    private const double RpInBoard = 10;                    // (seconds one stays in the board)
    /// <summary>One that was thrown and nobody's touched since, for so long: it goes. Drunk from, moved, knocked about - from the start again.</summary>
    private bool RpLeftLying(RpItem item) {
        var now = RpClock; var id = item.P.Id;
        var (lain, inBoard) = props.Flights.UpdateRest(id, item.Touched, item.P.Busy || lifted() == id || rpSliding == id || moving(id), now);
        // (in a board: not that long)
        return inBoard > 0 && lifted() != id ? now - inBoard > RpInBoard : now - lain > RpLiesFor;
    }
}
