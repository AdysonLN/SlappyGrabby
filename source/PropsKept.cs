using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Yours, from one place to the next: the game takes every object away between them.</summary>
/// <param name="track">Where someone is, for the scene. (The arms': 6.4i)</param>
/// <param name="handTaken">That hand of yours has something else. (6.4l)</param>
internal sealed class PropsKept(Props props, PropPack pack, DrinkColour colour, Func<nint, bool> track, Func<int, bool> handTaken, PropDoings doings) {
    private sealed record One(int Side, string Type, float Fill, bool Lit, bool Mouth, bool Auto, Vector3? Liquid, float Strength, bool Ice, bool Open, int Worn, float Wakes, string By);

    private List<One>? mine;
    private long keptAt;

    /// <summary>Not there again either.</summary>
    internal void Drop() => mine = null;

    internal void Keep() {
        var now = props.All.Where(i => i.From.Length == 0 && !i.Going && !i.Lent && !i.P.Placed && i.P.Pack == null)
            .Select(i => new One(i.P.Side is { } hand ? RpSide(hand) : 1, i.P.Type, i.P.Fill, i.P.Lit, i.P.Mouth && i.P.Side == null, doings.Auto(i), i.P.Liquid, i.P.Strength, i.P.IceOn, i.P.Uncapped, i.P.Side == null ? i.P.Worn : 0, i.P.Wakes, i.Whose.By)).ToList();
        if(now.Count > 0) (mine, keptAt) = (now, Environment.TickCount64);
    }

    /// <summary>Arrived: in your hands again as they were.</summary>
    internal void Take() {
        if(mine is not { } kept) return;
        if(!Client.IsLoggedIn || Environment.TickCount64 - keptAt > 180_000) { mine = null; return; }
        if(props.Me is not (not 0 and var me) || !Presence.Has(me) || !pack.Ready() || !track(me)) return;
        mine = null;
        // (the one between the lips first: it's taken in a hand to get there)
        foreach(var one in kept.OrderByDescending(k => k.Mouth || k.Worn > 0)) {
            if(props.Has(me, one.Side) != null || handTaken(one.Side) || props.Equip(me, one.Side, one.Type, one.Fill, out _) is not { } item) continue;
            if(one.By.Length > 0) item.Whose.Made(one.By);   // (somebody else's in the first place: still)
            var scene = props.SceneNow();
            if(item.P.Capacity > 0 && one.Liquid is { } liquid) {
                scene.SetColour(item.P.Id, liquid);
                scene.SetStrength(item.P.Id, one.Strength, one.Wakes);
                scene.SetIce(me, item.P.Id, one.Ice);
                scene.SetCap(item.P.Id, one.Open);
                item.Look = string.Empty;
                colour.Look(item);
            }
            if(one.Mouth) scene.PutInMouth(item.P.Id);
            if(one.Worn > 0) scene.Wear(item.P.Id, one.Worn);
            if(one.Lit) scene.SetLit(me, item.P.Id, true);
            doings.AutoSet(item, one.Auto);
        }
    }
}
