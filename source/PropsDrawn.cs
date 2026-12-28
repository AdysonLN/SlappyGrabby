using System;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>(The bone update) each prop put where it is: in the hand as that's ended up, or where it was put down - with what's in it, on it,
/// hanging off it.</summary>
internal sealed class PropsDrawn(Props props, PropModels models, PropFaces faces, PropCalm calm, PropHands hands, PropsDrawn.Others others) {
    /// <param name="Held">What swings or hangs from a hand or shoulder.</param>
    /// <param name="Ball">A ball that's off its hand.</param>
    internal sealed record Others(HeldThings Held, BallGame Ball);

    /// <summary>Put down, too far off for a model, and just as it was: nothing to do for it.</summary>
    internal static bool Rests(RpItem item) =>
        item is { Near: false, Shown: true, Spilling: false, Way: { Over: >= 1, WasDown: true } } && item.P is { Placed: true, Busy: false, Pack: null } p && p.Grip.At == item.DrawnAt && p.Grip.Turn == item.DrawnTurn;

    /// <summary>A prop out of sight: its stand-in not shown.</summary>
    internal void Hide(RpItem item) {
        item.P.Seen = null;                                 // (what goes by how it's drawn doesn't wait for that)
        if(!item.Shown && item.Hidden) return;
        var by = models.By((nint)item.P.Owner, item.Slot);
        if(!by.There) return;
        by.Show(false);
        (item.Shown, item.Hidden) = (false, true);
    }

    /// <summary>The prop put where it is: in the hand as that's ended up, or where it was put down.</summary>
    internal void Place(RpItem item, float dt) {
        var p = item.P;
        if((p.Still || calm.Is(item)) && calm.PutBack(item)) return;
        var who = (nint)p.Owner;
        (item.At, item.Turn) = (p.Grip.At, p.Grip.Turn);
        item.WasFor = p.Grip;
        var way = item.Way;
        // (in another hand than it was, or in none: nothing left of how it lay in that)
        if(!way.SameHand(p) || props.Exchanges.JustPassed(p.Id)) item.Even?.Forget();
        // (tossed: on its way, whatever the hand it\'s come out of is still at)
        if(props.Scene?.Flying(p) is { } flying) {
            (item.At, item.Turn) = (flying.At, flying.Turn);
            way.Finish();
        } else if(p.Pack is { } pack) {
            if(props.Find(pack.Id, out var from) && from.Shown) (item.At, item.Turn) = PropScene.InPack(p, new SlappyProps.Pose(from.DrawnAt, from.DrawnTurn)) is var inIt ? (inIt.At, inIt.Turn) : default;
        } else if(p.Side != null && !p.Mouth && !hands.RpAtHand(item)) return;
        var (lookAt, fresh) = way.To(p, item.Shown);
        if(lookAt is { } spot) faces.Heads.LookAt(who, spot, .7f);
        if(fresh) item.Fresh = true;
        if(p.Lit) item.Fresh = false;
        Vector3 at = item.At;
        var turn = item.Turn;
        if(way.Over < 1) {
            var owner = way.FromWho;
            (Vector3 At, Quaternion Turn)? stands = owner != 0 && Presence.Has(owner) && Root(owner, out var standsAt, out var standsTurn, out _) ? (standsAt, standsTurn) : null;
            (at, turn) = way.Step((item.DrawnAt, item.DrawnTurn), stands, at, turn, p.Rig.Kind == "smoke", lastDt);
            // (a glass: level all the way)
            if(p.Rig.Kind == "drink" && p.Side != null && !p.Busy && !p.Mouth) turn = Quaternion.Normalize(FromTo(Vector3.Transform(Vector3.UnitZ, turn), Vector3.Transform(Vector3.UnitZ, p.Grip.Turn)) * turn);
        } else way.Stay(at, turn, !p.Placed && Root(who, out var stoodAt, out var stoodTurn, out _) ? (who, stoodAt, stoodTurn) : default);
        if(p.Rig.Kind == "ball") others.Ball.RpBallOff(item, ref at, ref turn, dt);
        item.Shown = true;
        way.Drawn(at, turn, lastDt);
        (item.DrawnAt, item.DrawnTurn) = (at, turn);
        RpFallsOff(item, at, turn);
        p.Seen = new SlappyProps.Pose(at, turn);
        TurnedOver(item, turn, dt, p.Side is { } lifts && !p.Busy && hands.RpArmWeight(who, RpSide(lifts)) < .75f);
        var parts = Parts(item, at, turn, dt);
        var by = models.By(who, item.Slot);
        if(!by.There) return;
        // (the one it takes over from: there too, till this one's been drawn)
        var swell = props.Exchanges.Swell(p);
        if(models.Before(who, item.Slot) is { There: true } before) PropBones.Put(item, before, p.Rig, parts, at, turn, p.Size * swell * MathF.Max(p.Pack?.Show ?? p.Show, .0001f));
        PropBones.Put(item, by, p.Rig, parts, at, turn, p.Size * swell * MathF.Max((p.Pack?.Show ?? p.Show) * (p.Brought || p.Pack != null ? 1 : SmoothStep(item.There)), .0001f));
        calm.Keep(item, by.Model);
    }

    /// <summary>A prop's parts - a drink's own with them, level however its glass is held.</summary>
    private Part[] Parts(RpItem item, Vector3 at, Quaternion turn, float dt) {
        var p = item.P;
        if(p.Rig.Many != 0 || p.Rig.Kind == "fan") return others.Held.Parts(item, at, turn) ?? RpManyParts(item, at, turn, dt);
        if(p.Rig.Kind != "drink") return p.Parts;
        item.Drink ??= DrinkLevel.For(p.Rig);
        if(item.Drink is not { } drink) return p.Parts;
        item.DrinkParts ??= new Part[DrinkLevel.Bones];
        item.Slosh.Step(at, dt);
        var back = Quaternion.Inverse(turn);
        // (as good as level still: as it was)
        var level = Vector3.Transform(item.Slosh.Up, back); var ease = LevelEase(at);
        if(item.LevelFill != p.Fill || Vector3.DistanceSquared(level, item.LevelUp) > ease * ease) { drink.Pose(item.DrinkParts, level, p.Fill); (item.LevelUp, item.LevelFill) = (level, p.Fill); }
        Array.Copy(p.Parts, item.DrinkParts, 16);
        if(p.Rig.Ice.Length > 0) {
            var up = Vector3.Transform(Vector3.UnitY, back);
            item.Ice.Pose(item.DrinkParts, p.Rig, p.IceOn, p.IceOn && !item.Dropped, up, drink.Up, drink.Level, p.Fill > 0, Vector3.Transform(item.Slosh.Push, back) / p.Size, dt);
        }
        if(p.Rig.Tops.Length > 0 || p.Rig.Straw.Length > 0 || p.Rig.Garnish.Length > 0) {
            var step = Math.Clamp(dt, 0, .1f);
            item.Stands = Math.Clamp(item.Stands + (p.Placed ? 4 : -6) * step, 0, 1);
            StrawTurns(item);
            // (its end to whoever's drinking, or about to: it swings round there)
            if(p.ByStraw && !p.Placed && faces.Mouths.LipsOf(props.Holder(p)) is { } mouth) {
                var to = Vector3.Transform(mouth.Lips.At - at, back);
                if(to.X * to.X + to.Y * to.Y > 1e-4f) item.StrawBy = SwingBetween(item.StrawBy, GlassTops.StrawTo(to), 1 - MathF.Exp(-step * (p.Busy ? 14 : 4)));
            }
            // (turned over: all of it's gone but what's stuck to the rim)
            // (stirred with: round and round)
            p.StrawAt = item.StrawBy;
            GlassTops.Pose(item.DrinkParts, p.Rig, item.Dropped ? p.Tops & (Top.Salt | Top.Lid) : p.Tops, drink, p.Fill, item.Stands, item.StrawBy + p.Turns);
        }
        return item.DrinkParts;
    }

    // ---- parts of a big one: its glass and what's behind it, the hose a rope of its own
    private Part[] RpManyParts(RpItem item, Vector3 at, Quaternion turn, float dt) {
        var p = item.P;
        if(props.Games.Of(item)?.Parts(item) is { } played) return played;
        if(item.DrinkParts == null) { item.DrinkParts = new Part[DrinkLevel.Bones]; Array.Fill(item.DrinkParts, Part.Identity); }
        Array.Copy(p.Parts, item.DrinkParts, p.Parts.Length);
        if(p.Rig.Kind != "hose") return item.DrinkParts;
        var rope = item.Rope ??= new HoseRope(p.Rig);
        if(p.On == null || p.Pack != null || !props.Find(p.On.Id, out var pipe) || !pipe.Shown) return item.DrinkParts;
        var port = p.On.Rig.Ports[p.Notch];
        Vector3 World(Vector3 socket) => pipe.DrawnAt + Vector3.Transform((socket - p.On.Rig.Anchor) * p.On.Size, pipe.DrawnTurn);
        var end = at + Vector3.Transform((new Vector3(0, 0, p.Rig.Chain[1]) - p.Rig.Anchor) * p.Size, turn);
        rope.Step(dt, end, Vector3.Transform(Vector3.UnitZ, turn), World(new(port[0], port[1], port[2])), Vector3.Transform(Vector3.Normalize(new(port[3], port[4], port[5])), pipe.DrawnTurn), p.Size, item.Ground.Under);
        rope.Pose(item.DrinkParts, p.Rig, at, turn, p.Size);
        return item.DrinkParts;
    }

    /// <summary>Stirred with it: from then on it is where that left it, and swings round to a face from there. (Added on for good, it was as far
    /// past the lips as it had been stirred round.)</summary>
    private void StrawTurns(RpItem item) {
        var p = item.P;
        if(p.Turns == 0 || props.Scene?.Doing(p.Id) is { Action: Use.Stir }) return;
        (item.StrawBy, p.Turns) = (SwingWrap(item.StrawBy + p.Turns), 0);
    }

    /// <summary>An open glass turned over (its mouth past level, downwards): out it all runs. A bottle's corked.</summary>
    internal static void TurnedOver(RpItem item, Quaternion turn, float dt, bool lifted = false) {
        var p = item.P;
        // (on its way up into the hand, or down out of it, it hangs off to the side a moment: nothing runs out for that)
        item.Flipped = !lifted && p.Rig.Kind == "drink" && !PropScene.Shut(p) && Vector3.Transform(Vector3.UnitZ, turn).Y < (p.Placed && p.Lies != null ? item.Flipped ? .40f : .30f : item.Flipped ? -.10f : -.17f);
        item.Spilling = item.Flipped && !p.Busy && p.Fill > 0;
        if(p.Fill > 0) item.Dropped = false;
        if(!item.Spilling) return;
        p.Fill = MathF.Max(0, p.Fill - dt * Math.Clamp(170 / MathF.Max(p.Capacity, 1), .55f, 1.8f));
        if(p.Fill < .004f) { p.Fill = 0; item.Dropped = true; }
    }

    /// <summary>How far a drink may tip in its glass before it's levelled again: nothing you could see from where you are.</summary>
    private static float LevelEase(Vector3 at) => CameraPosition(out var camera) && Vector3.Distance(camera, at) is var far ? Math.Clamp(MathF.Max(far * .0004f, .0006f + (far - 5) * .0022f), .0006f, .05f) : .0006f;
}
