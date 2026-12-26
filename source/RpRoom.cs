using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// Room for the props' models: the game has only so many objects, everyone's around among them. Yours come first, always; what's
// left goes to the pairs nearest you - no room any more, the furthest one's goes.
public sealed partial class Plugin {
    private const int RpModelsMost = 40;                   // (at once, everyone's)
    private int rpModelsNow = RpModelsMost;                // (...as many as there's been room for)
    private long rpNoRoomAt, rpRoomAt;

    /// <summary>Which of the pairs' props have a model: the nearest to you, as many as there's room for. One that has it keeps
    /// it till another's clearly nearer.</summary>
    internal static void RpShare(List<(RpItem Item, float Away)> pairs, int room) {
        pairs.Sort((a, b) => (a.Item.Near ? a.Away * .85f : a.Away).CompareTo(b.Item.Near ? b.Away * .85f : b.Away));
        for(var i = 0; i < pairs.Count; i++) pairs[i].Item.Near = i < room;
    }

    private int RpRoomFor() => propModels.RoomFor(RpTests(), rpModelsNow);
    private readonly List<(RpItem, float)> rpSharing = new(), rpMineSharing = new();

    private void RpWhoHasModels() {
        // (it was full: a little more tried again after a while)
        var now = Environment.TickCount64;
        if(rpModelsNow < RpModelsMost && now - rpNoRoomAt > 15000 && now - rpRoomAt > 5000) { rpModelsNow++; rpRoomAt = now; }
        rpSharing.Clear();
        rpMineSharing.Clear();
        var mine = 0;
        var isLoose = propModels.Loose;
        var here = SelfActor() is { } me && Root(me.Address, out var at, out _, out _) ? at : (Vector3?)null;
        foreach(var item in rpItems.Values) {
            // (thrown: it goes on being seen, where it comes to lie too. In a hand again: as any other)
            if(item.Flew && !item.P.Placed) item.Flew = false;
            if(item.Thrown && !item.P.Placed && item.P.Side != null) (item.Thrown, item.InBoard) = (false, 0);
            if(item.Test && !item.P.Placed && RpCountOf((nint)item.P.Owner) < RpMost) item.Test = false;   // (picked up: one like any other, pairs see it)
            var seen = item.Flew || item.Test || PropScene.Fixture(item.P.Rig.Kind) ? RpFlewSeen : RpSeenTo(item.P, isLoose);
            // (put down: only while you're near enough to make it out)
            if(item.P.Placed && here is { } from && Vector3.Distance(from, item.P.PutAt) > (item.Near ? seen * 1.125f : seen)) { item.Near = false; continue; }
            if(item.From.Length == 0) {
                if(item.P.Placed && here is { } by) rpMineSharing.Add((item, Vector3.Distance(by, item.P.PutAt))); else { item.Near = true; mine++; }
                continue;
            }
            var spot = item.P.Placed ? item.P.PutAt : Root((nint)item.P.Owner, out var theirs, out _, out _) ? theirs : (Vector3?)null;
            var away = here is { } h && spot is { } s ? Vector3.Distance(h, s) : float.MaxValue;
            if(away > (item.Near ? RpModelsUntil : RpModelsWithin)) { item.Near = false; continue; }
            rpSharing.Add((item, away));
        }
        // (yours: all of them, if there's room for so many at all)
        RpShare(rpMineSharing, Math.Max(0, RpRoomFor() - mine));
        mine += Math.Min(rpMineSharing.Count, Math.Max(0, RpRoomFor() - mine));
        RpShare(rpSharing, Math.Max(0, RpRoomFor() - mine));
    }

    /// <summary>No object left for a prop's model. One of yours: two of the furthest pairs' go for it.</summary>
    private void RpNoRoom(nint holder) {
        var now = Environment.TickCount64;
        // (those taken away are a moment gone before there's room)
        if(now - rpNoRoomAt < 700) return;
        rpNoRoomAt = now;
        int mine = 0, theirs = 0;
        foreach(var item in rpItems.Values) if(item.From.Length == 0) mine += !item.P.Placed || StandInOf((nint)item.P.Owner, item.Slot) != 0 ? 1 : 0; else if(StandInOf((nint)item.P.Owner, item.Slot) != 0) theirs++;   // (stand-ins only: a loose one takes no room)
        rpModelsNow = RpRoomLeft(mine, theirs, SelfActor()?.Address == holder);
        Log.Warning($"[props] no object free for a prop: {theirs} of pairs' shown, {Math.Max(0, rpModelsNow - mine)} from now on");
    }

    internal static int RpRoomLeft(int mine, int theirs, bool forMine) => mine + Math.Max(0, theirs - (forMine ? 2 : 0));

    // ---- yours, from one place to the next: the game takes every object away between them

    internal sealed record RpKept(int Side, string Type, float Fill, bool Lit, bool Mouth, bool Auto = false, Vector3? Liquid = null, float Strength = 0, bool Ice = true, bool Open = false, int Worn = 0, float Wakes = 0);
    private List<RpKept>? rpKept;
    private long rpKeptAt;

    private void RpKeepMine() {
        var mine = rpItems.Values.Where(i => i.From.Length == 0 && !i.Going && !i.Lent && !i.P.Placed && i.P.Pack == null)
            .Select(i => new RpKept(i.P.Side is { } hand ? RpSide(hand) : 1, i.P.Type, i.P.Fill, i.P.Lit, i.P.Mouth && i.P.Side == null, i.Auto, i.P.Liquid, i.P.Strength, i.P.IceOn, i.P.Uncapped, i.P.Side == null ? i.P.Worn : 0, i.P.Wakes)).ToList();
        if(mine.Count > 0) (rpKept, rpKeptAt) = (mine, Environment.TickCount64);
    }

    /// <summary>Arrived: in your hands again as they were.</summary>
    private void RpTakeKept() {
        if(rpKept is not { } kept) return;
        if(!Client.IsLoggedIn || Environment.TickCount64 - rpKeptAt > 180_000) { rpKept = null; return; }
        if(SelfActor() is not { } me || !ObjectAlive(me.Address) || !propPack.RpReady() || !RpTrack(me.Address)) return;
        rpKept = null;
        // (the one between the lips first: it's taken in a hand to get there)
        foreach(var one in kept.OrderByDescending(k => k.Mouth || k.Worn > 0)) {
            if(RpHas(me.Address, one.Side) != null || toyInHand[one.Side] >= 0 || RpEquip(me.Address, one.Side, one.Type, one.Fill, out _) is not { } item) continue;
            if(item.P.Capacity > 0 && one.Liquid is { } liquid) {
                rpScene!.SetColour(item.P.Id, liquid);
                rpScene.SetStrength(item.P.Id, one.Strength, one.Wakes);
                rpScene.SetIce(me.Address, item.P.Id, one.Ice);
                rpScene.SetCap(item.P.Id, one.Open);
                item.Look = string.Empty;
                drinkColour.Look(item);
            }
            if(one.Mouth) rpScene!.PutInMouth(item.P.Id);
            if(one.Worn > 0) rpScene!.Wear(item.P.Id, one.Worn);
            if(one.Lit) rpScene!.SetLit(me.Address, item.P.Id, true);
            RpAutoSet(item, one.Auto);
        }
    }
}
