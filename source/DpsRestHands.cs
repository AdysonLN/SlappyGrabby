using System;
using System.Linq;
using System.Numerics;
using Ape;

namespace GrabbySlappy;

internal sealed partial class Holds {
    private readonly HandHold?[] dpsRestHands = new HandHold?[2];
    internal HandHold? Resting(int side) => dpsRestHands[side];
    internal void ForgetRest(int side) => dpsRestHands[side] = null;

    internal void Rest(HandSlots hands, int side, HandHold hold) {
        startGrip(hold);
        hands.Take(side, hold);
        dpsRestHands[side] = hold;
    }
}

// Your free hands resting on the one you're in a DPS with (Settings.DpsRestHands): on their hips,
// thighs, butt or breasts as APE measured them, each hand on the side of them nearer it. Plain holds on their skin,
// made as a hug's are, through the rebuilt arm only (ArmHold.cs): it holds there, or it's refused and the arm stays as
// animated - never one placed without minding them, which can go through them (Hands.cs drops it then, and it's tried again a
// few seconds on).
// A hand taken off by anything else (a key, another hold) isn't put back till that DPS is over; a mouse grab's let go
// leaves them be. Needs MeasuredSpots; never in GPose (put back after), in a hug, on a hand DPS, with a
// titjob between your breasts, on a Lalafell or a child (not measured).
internal sealed class RestingHands(Settings config, Scene scene, Holds holds, Hugging hugging, PropDoings propDoings,
    Arms arms, SkinNow skinNow, Names names, Leans leans) {
    private const float DpsRestNear = 0.03f;   // (m, at rest: the skin point taken is this near the measured spot at most)
    private const double DpsRestGrace = 2, DpsRestRetry = 3;   // (s: a DPS gone this long is over - a redraw, a frame unresolved isn't; a hand Slappy took off rests again after this)
    private readonly bool[] dpsRestLeft = new bool[2];   // (taken off by something else, or nowhere to go: not again with them)
    private readonly double[] dpsRestRetryAt = new double[2];
    private nint dpsRestOn;
    private int dpsRestWhere;
    private double dpsRestSeen;

    internal bool DpsRestWanted => config.DpsRestHands > 0 && config.MeasuredSpots && config.UseHands && config.Enabled;

    /// <summary>Who your hands may rest on: the first you're in a DPS with that isn't one into a hand (0: nobody).</summary>
    internal nint DpsRestPartner(nint me) {
        if(me == 0) return 0;
        foreach(var (from, on, which, _) in scene.Dps) {
            // (not into a hand - nor between your own breasts: those hands are the titjob's, Tits.cs)
            if(DpsLink.Hand(which) || from == on || (which == DpsTits && on == me)) continue;
            var other = from == me ? on : on == me ? from : 0;
            if(other != 0 && ObjectAlive(other)) return other;
        }
        return 0;
    }

    /// <summary>(Every frame, UI) your free hands put on them, and taken off again when the DPS is over.</summary>
    internal unsafe void UpdateDpsRest() {
        var acting = holds.ActingNow;
        var hands = acting.Hands;
        var me = acting.Self?.Address ?? 0;
        var now = clock.Elapsed.TotalSeconds;
        var wanted = DpsRestWanted && !Client.IsGPosing && hugging.Target == 0;
        var partner = wanted ? DpsRestPartner(me) : 0;
        // (gone a moment - a redraw, a frame unresolved: still them)
        if(partner != 0) dpsRestSeen = now;
        else if(wanted && dpsRestOn != 0 && now - dpsRestSeen < DpsRestGrace && ObjectAlive(dpsRestOn)) partner = dpsRestOn;
        if(partner != dpsRestOn || config.DpsRestHands != dpsRestWhere) {
            dpsRestLeft[0] = dpsRestLeft[1] = false;
            dpsRestRetryAt[0] = dpsRestRetryAt[1] = 0;
            (dpsRestOn, dpsRestWhere) = (partner, config.DpsRestHands);
            // (another place set: off the old one, onto the new)
            for(var side = 0; side < 2; side++)
                if(holds.Resting(side) is { } was) {
                    if(hands[side] == was && !was.Releasing) was.LetGo(HandRelease.DpsEnded);
                    holds.ForgetRest(side);
                }
        }
        for(var side = 0; side < 2; side++) {
            if(holds.Resting(side) is not { } held) continue;
            if(held.Releasing || hands[side] != held) {
                // (let go by something else: left so. Taken off by Slappy - the rebuilt arm didn't take it: a kiss, say -
                // rested again in a moment. So is one off to slap)
                if(held.Actor == partner) {
                    if(hands[side] is not { Slap: true } && (held.Releasing || hands[side] != null)) dpsRestLeft[side] = true;
                    else dpsRestRetryAt[side] = now + DpsRestRetry;
                }
                holds.ForgetRest(side);
            } else if(held.Actor != partner) {
                held.LetGo(HandRelease.DpsEnded);
                holds.ForgetRest(side);
            }
        }
        if(partner == 0 || LalaGuard(partner)) return;
        bool Free(int side) => hands[side] == null && holds.Parked[side] == null && !dpsRestLeft[side] && now >= dpsRestRetryAt[side] &&
            propDoings.FreeHand(me, side) && (leans.ArmsOf(me) >> side & 1) == 0;   // (nor one with something in it, or on a table)
        if(!Free(0) && !Free(1)) return;
        RequestSkin(partner);
        RequestSurface(partner);
        // (their body and the two of you made ready for the rebuilt arm - UpdateArmBody: else it'd be left off)
        if(MeasuredFor(partner) is not { } m || !arms.ArmReadyFor(me, partner) || Skin(partner) is not { } cloud ||
           !Root(partner, out var theirAt, out var theirTurn, out var theirScale) || !Root(me, out var myAt, out var myTurn, out var myScale)) return;
        // (their left and right one's skin points; each of your hands to the one nearer its shoulder, both as posed now - the
        // body's turn says nothing in a paired animation, which faces you in the bones)
        var herPose = Pose(partner, out _);
        if(herPose == null) return;
        var spots = new[] { DpsRestSpot(m.Shape!, config.DpsRestHands, true), DpsRestSpot(m.Shape!, config.DpsRestHands, false) };
        var vertices = new int[2];   // (no function over them: it'd be made every frame, with no DPS on too)
        for(var k = 0; k < 2; k++) vertices[k] = spots[k] is { } spot ? DpsRestVertex(cloud, spot) : -1;
        var placed = new Vector3[2];
        for(var k = 0; k < 2; k++)
            if(vertices[k] >= 0 && skinNow.SkinPointNow(BodyFor(partner), herPose, cloud, cloud.Vertices[vertices[k]], out var model, out _)) placed[k] = theirAt + Vector3.Transform(model * theirScale, theirTurn);
            else vertices[k] = -1;
        var shoulders = new Vector3[2];
        for(var side = 0; side < 2; side++)
            shoulders[side] = ModelPoint(me, BodyFor(me), $"j_ude_a_{SideName[side]}", out var shoulder) ? myAt + Vector3.Transform(shoulder * myScale, myTurn) : myAt;
        var straight = vertices[0] < 0 || vertices[1] < 0 ||
            Vector3.Distance(shoulders[0], placed[0]) + Vector3.Distance(shoulders[1], placed[1]) <= Vector3.Distance(shoulders[0], placed[1]) + Vector3.Distance(shoulders[1], placed[0]);
        for(var side = 0; side < 2; side++) {
            if(!Free(side)) continue;
            var k = straight ? side : 1 - side;
            var vertex = vertices[k];
            if(vertex < 0) {
                dpsRestLeft[side] = true;
                if(LoggingOn) Log.Warning($"[dps rest] the {new OurText(SideName[side])} hand: {(spots[k] == null ? "that part wasn't measured" : "no skin point near the measured spot")} on {names.Who(partner)}");
                continue;
            }
            var v = cloud.Vertices[vertex];
            var at = theirAt + Vector3.Transform(v.Rest * theirScale, theirTurn);
            var hold = HandHold.OnSkin(side, partner,
                new(at, SafeNormal(Vector3.Transform(v.RestNormal, theirTurn), SafeNormal(at - myAt, Vector3.UnitZ)),
                    Vector3.Normalize(Vector3.Transform(Vector3.UnitY, theirTurn)), theirScale.Y),
                cloud, vertex, dpsRest: true);
            holds.Rest(hands, side, hold);
            if(LoggingOn) Log.Trace("dps rest", $"the {new OurText(SideName[side])} hand rests on {names.Who(partner)} (skin point {vertex})");
        }
    }

    /// <summary>Where on them a hand rests (their own left or right): the side of the hips, the outside of a thigh a third of
    /// the way down, the round of a cheek, the front of a breast. Null: not measured.</summary>
    internal static BodySpot? DpsRestSpot(BodyShape shape, int where, bool left) => where switch {
        1 => shape.Hips is { } hips ? left ? hips.Left : hips.Right : null,
        2 => shape.Limbs.FirstOrDefault(l => l.Area == BodyArea.Thigh && l.Side == (left ? BodySide.Left : BodySide.Right)) is { Cuts.Length: > 0 } thigh
            ? left ? thigh.Cuts[thigh.Cuts.Length / 3].Left : thigh.Cuts[thigh.Cuts.Length / 3].Right : null,
        3 => shape.Butt(left)?.Front,
        4 => shape.Breast(left)?.Front,
        _ => null,
    };

    /// <summary>The skin point nearest a measured spot, facing its way (both at rest). -1: none near.</summary>
    internal static int DpsRestVertex(SkinCloud cloud, BodySpot spot) {
        var best = -1;
        var nearest = DpsRestNear * DpsRestNear;
        foreach(var v in cloud.Vertices) {
            if(Vector3.Dot(v.RestNormal, spot.RestFacing) <= 0) continue;
            var off = Vector3.DistanceSquared(v.Rest, spot.Rest);
            if(off < nearest) { nearest = off; best = v.Index; }
        }
        return best;
    }

    internal static readonly string[] DpsRestNames = { "Off", "Hips", "Thighs", "Butt", "Breasts" };
}
