using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The phone while someone's carried. The carry puts both bodies where they go late in the frame: the phone's held after
// it, by either of them, from the body as it's lying or hanging then - the back left to the carry, and the hand kept out
// of the other one. And what's tied to a hand - a leash, a balloon's string - goes on it last of all, wherever a phone's
// turn, a carry, a kiss or a crouch has taken the hand and whoever's on the other end.
public sealed partial class Plugin {
    /// <summary>Which hand of theirs has a phone in it just now (the phone's got that arm): 0, 1 - or -1.</summary>
    private int CarryPhoneSide(nint actor) => phoneWeight.TryGetValue(actor, out var w) && w > 0 ? phone.SideOf(actor) : -1;

    private bool InCarry(nint who) {
        return scene.InCarryPose(who) || scene.Carries.Moves(who);
    }

    /// <summary>A fist (model space) kept out of whoever's carrying them, or carried by them.</summary>
    private unsafe Vector3 StickGripInCarry(nint actor, Vector3 grip, float scale, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, Vector3 outside) {
        Span<Ape.Sweep> limbs = stackalloc Ape.Sweep[4];
        var undo = Quaternion.Inverse(rootTurn);
        foreach(var c in scene.Carries) {
            if(c.Drag || c.Weight <= .001f || c.Carrier != actor && c.Carried != actor) continue;
            var other = c.Carrier == actor ? c.Carried : c.Carrier;
            if(!ObjectAlive(other) || !Root(other, out var at, out var turn, out var size)) continue;
            var pose = Pose(other, out _);
            if(pose == null || pose->ModelInSync == 0) continue;
            var body = HandBody(other);
            // The radii already go by the holder's arm. Only the ends come from the other body.
            Vector3 Here(Vector3 model) => Vector3.Transform(at + Vector3.Transform(model * size, turn) - rootAt, undo) / rootScale;
            var count = StickThighs(body, pose, scale, limbs);
            for(var i = 0; i < count; i++) {
                var thigh = limbs[i];
                limbs[i] = thigh with { A = Here(thigh.A), B = Here(thigh.B) };
            }
            if(Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) && Read(pose, BoneIndex(body, pose, "j_kubi"), out var neck, out _)) {
                var top = Here(neck);
                limbs[count++] = new(Here(hips), top, .22f * scale, .22f * scale);
                if(Read(pose, BoneIndex(body, pose, "j_kao"), out var head, out _)) {
                    var face = Here(head);
                    limbs[count++] = new(top, face + (face - top) * .8f, .17f * scale, .17f * scale);
                }
            }
            grip = ArmPlacer.Outside(grip, outside, limbs[..count]);
        }
        return grip;
    }
}

internal sealed partial class LeashRopes {
    // ---- what's tied to a hand

    private readonly List<(LeashRope Rope, nint Holder, int Side, nint Leashed, nint Minion, int Slot)> ropesNow = new();   // (this frame's leashes, their ends still to be tied)
    private readonly Dictionary<(nint, int), (int Frame, Vector3 At)> fistsDrawn = ByAddress.Map<(nint, int), (int Frame, Vector3 At)>(k => k.Item1);   // (each leash hand as it was drawn, off where its owner stands)

    /// <summary>(Once every body's where it's going to be) the leashes put between the hands and whoever's on them.</summary>
    internal void TieLeashes() {
        if(ropesNow.Count == 0) return;
        leashArms.MoveFists();
        ByAddress.MakeRoom(fistsDrawn, 64);
        foreach(var (rope, holder, side, leashed, minion, slot) in ropesNow) {
            if(!ObjectAlive(holder) || leashed != 0 && !ObjectAlive(leashed)) continue;
            if(leashed != 0) skinNow.Forget(leashed);   // (a spot on their skin: as they are now)
            PoseLeash(rope, holder, side, leashed, minion, slot);
            if(leashArms.FistPoint(holder, side, out var fist, out _) && Root(holder, out var at, out var turn, out _))
                fistsDrawn[(holder, side)] = (renderFrame, Vector3.Transform(fist - at, Quaternion.Inverse(turn)));
        }
        ropesNow.Clear();
    }

    /// <summary>(Before anything's posed) a leash hand where it was drawn last frame, if a phone or a carry has it
    /// somewhere the game doesn't.</summary>
    internal bool FistDrawn(nint holder, int side, bool moved, out Vector3 fist) {
        fist = default;
        if(!moved) return false;
        if(!fistsDrawn.TryGetValue((holder, side), out var was) || was.Frame < renderFrame - 2 || !Root(holder, out var at, out var turn, out _)) return false;
        fist = at + Vector3.Transform(was.At, turn);
        return true;
    }
}

internal sealed partial class LeashArms {
    internal void MoveFists() {
        // (a fist noted before Customize+ was undone on its arm: gone along with the hand since)
        foreach(var key in new List<(nint, int)>(leashFistPosed.Keys)) {
            var (actor, side) = key;
            var was = leashFistPosed[key];
            // (a carry posed the arm afresh: as it is)
            if(scene.InCarryPose(actor)) {
                leashFistPosed.Remove(key);
                leashFistPosed[key] = FistPoint(actor, side, out var fistNow, out var strapNow) ? was with { At = fistNow, Strap = strapNow, Known = false } : was;
                continue;
            }
            if(!was.Known || !LeashHand(actor, side, out var handAt, out var handTurn)) continue;
            var turned = Quaternion.Normalize(handTurn * Quaternion.Inverse(was.HandTurn));
            leashFistPosed[key] = was with { At = handAt + Vector3.Transform(was.At - was.HandAt, turned), Strap = Vector3.Transform(was.Strap, turned), HandAt = handAt, HandTurn = handTurn };
        }
    }

    /// <summary>The hand's own joint (world).</summary>
    private unsafe bool LeashHand(nint actor, int side, out Vector3 at, out Quaternion turn) {
        at = default; turn = Quaternion.Identity;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        if(!Read(pose, BoneIndex(HandBody(actor), pose, "j_te_" + SideName[side]), out var model, out var modelTurn)) return false;
        at = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        turn = Quaternion.Normalize(rootTurn * modelTurn);
        return true;
    }
}
