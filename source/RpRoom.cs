using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>Room for the props' models: the game has only so many objects, everyone's around among them. Yours come first, always; what's
/// left goes to the pairs nearest you - no room any more, the furthest one's goes. And how far off which prop's to be seen: as far as
/// there's something to make out.</summary>
internal sealed class PropRoom(Props props, PropModels models) {
    private const int Most = 40;                           // (at once, everyone's)
    private const float Within = 66, Until = 80;           // (m: a pair's model kept loaded)
    private const float SeenStand = 7;                     // (metres from you: a model for one that's put down, a stand-in)
    private const float SeenLeast = 22, SeenMost = 60, SeenBy = 300;   // (...a loose one: so many metres for each of its length - some 4 pixels of it at 1080; let go of an eighth further off)
    /// <summary>...one that's been thrown.</summary>
    internal const float FlewSeen = 60;

    private int most = Most;                               // (...as many as there's been room for)
    private long fullAt, triedAt;
    private readonly List<(RpItem, float)> pairs = new(), yours = new();   // (put down, or a pair's: how far off)

    private int For() => models.RoomFor(props.Tests(), most);

    internal void Step() {
        // (it was full: a little more tried again after a while)
        var now = Environment.TickCount64;
        if(most < Most && now - fullAt > 15000 && now - triedAt > 5000) { most++; triedAt = now; }
        pairs.Clear();
        yours.Clear();
        var mine = 0;
        var isLoose = models.Loose;
        var here = props.Me is not 0 and var you && Root(you, out var at, out _, out _) ? at : (Vector3?)null;
        foreach(var item in props.All) {
            // (thrown: it goes on being seen, where it comes to lie too. In a hand again: as any other)
            if(item.Flew && !item.P.Placed) item.Flew = false;
            if(item.Thrown && !item.P.Placed && item.P.Side != null) (item.Thrown, item.InBoard) = (false, 0);
            if(item.Test && !item.P.Placed && props.CountOf((nint)item.P.Owner) < RpMost) item.Test = false;   // (picked up: one like any other, pairs see it)
            var seen = item.Flew || item.Test || PropScene.Fixture(item.P.Rig.Kind) ? FlewSeen : SeenTo(item.P, isLoose);
            // (put down: only while you're near enough to make it out)
            if(item.P.Placed && here is { } from && Vector3.Distance(from, item.P.PutAt) > (item.Near ? seen * 1.125f : seen)) { item.Near = false; continue; }
            if(item.From.Length == 0) {
                if(item.P.Placed && here is { } by) yours.Add((item, Vector3.Distance(by, item.P.PutAt))); else { item.Near = true; mine++; }
                continue;
            }
            var spot = item.P.Placed ? item.P.PutAt : Root((nint)item.P.Owner, out var theirs, out _, out _) ? theirs : (Vector3?)null;
            var away = here is { } h && spot is { } s ? Vector3.Distance(h, s) : float.MaxValue;
            if(away > (item.Near ? Until : Within)) { item.Near = false; continue; }
            pairs.Add((item, away));
        }
        // (yours: all of them, if there's room for so many at all)
        Share(yours, Math.Max(0, For() - mine));
        mine += Math.Min(yours.Count, Math.Max(0, For() - mine));
        Share(pairs, Math.Max(0, For() - mine));
    }

    /// <summary>No object left for a prop's model. One of yours: two of the furthest pairs' go for it.</summary>
    internal void None(nint holder) {
        var now = Environment.TickCount64;
        // (those taken away are a moment gone before there's room)
        if(now - fullAt < 700) return;
        fullAt = now;
        int mine = 0, theirs = 0;
        foreach(var item in props.All) if(item.From.Length == 0) mine += !item.P.Placed || models.StandInOf((nint)item.P.Owner, item.Slot) != 0 ? 1 : 0; else if(models.StandInOf((nint)item.P.Owner, item.Slot) != 0) theirs++;   // (stand-ins only: a loose one takes no room)
        most = Left(mine, theirs, props.Me == holder);
        Log.Warning($"[props] no object free for a prop: {theirs} of pairs' shown, {Math.Max(0, most - mine)} from now on");
    }

    internal static int Left(int mine, int theirs, bool forMine) => mine + Math.Max(0, theirs - (forMine ? 2 : 0));

    /// <summary>Which of the pairs' props have a model: the nearest to you, as many as there's room for. One that has it keeps
    /// it till another's clearly nearer.</summary>
    internal static void Share(List<(RpItem Item, float Away)> pairs, int room) {
        pairs.Sort((a, b) => (a.Item.Near ? a.Away * .85f : a.Away).CompareTo(b.Item.Near ? b.Away * .85f : b.Away));
        for(var i = 0; i < pairs.Count; i++) pairs[i].Item.Near = i < room;
    }

    /// <summary>How far off it's still something, put down: by how long it is. (A stand-in's one of the few characters there are: near by only.)</summary>
    private static float SeenTo(Prop p, bool loose) {
        if(!loose) return SeenStand;
        if(p.Rig.Box.Length != 6) return SeenLeast;
        var longest = MathF.Max(p.Rig.Box[3] - p.Rig.Box[0], MathF.Max(p.Rig.Box[4] - p.Rig.Box[1], p.Rig.Box[5] - p.Rig.Box[2])) * p.Size;
        return Math.Clamp(longest * SeenBy, SeenLeast, SeenMost);
    }
}
