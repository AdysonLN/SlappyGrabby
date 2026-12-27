using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Collects on-screen grabbable body-part and hair-lock circles for nearby eligible characters.</summary>
internal sealed class GrabCircles(Settings config, Companions companions, LooseChains looseChains, Holds holds, Func<Nearby> NearYou, Func<nint, bool> MayPickPlayer,
    Func<nint, bool> HairRefused, Func<nint> pressed) {
    // a body on the bind pose of the example character: hip to knee is 0.356 m
    private const float ThighLength = 0.356f;

    /// <summary>The circles of every part in reach: on screen, not too far from the camera, sized to the character.</summary>
    internal void FindTargets(Acting acting, List<Target> targets, List<nint> pickActors) {
        targets.Clear();
        pickActors.Clear();
        if(!CameraPosition(out var camera)) return;
        var self = Objects.LocalPlayer;
        var gpose = Client.IsGPosing;
        var range = config.MaxDistance * 2.5f + 2;
        var near = NearYou();
        foreach(var obj in Objects) {
            if(obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter) continue;   // (Lalafell too: only some parts - LalaGuard)
            // in GPose the world's characters stay behind, hidden, under the GPose copies: only the copies count
            if(gpose && obj.ObjectIndex < 200) continue;
            if(Vector3.DistanceSquared(camera, obj.Position) > range * range) continue;
            // (only those near you, as their skin is picked: from you, not the camera - zoomed out, you'd be too far yourself.
            // Not in GPose: its actors are put about as you like)
            if(!gpose && !near.Has(obj.Address)) continue;
            if(companions.HiddenForClone(obj.Address)) continue;   // (an NPC hidden while its copy walks with you)
            // (Actor Hands: "yourself" is the actor whose hands they are)
            var isSelf = acting.Actor is { } actor ? obj.Address == actor.Address
                : self != null && (obj.Address == self.Address || (gpose && Presence.IsCopyOf(obj, self)));
            if(isSelf ? !config.Self : !config.Others) continue;
            // other players: only your pairs (GPose's own copies aside); NPCs: anyone
            if(!isSelf && obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && !gpose && !MayPickPlayer(obj.Address)) continue;
            pickActors.Add(obj.Address);
            AddTargets(obj.Address, camera, targets);
        }
    }

    private readonly List<Target> hairAimTargets = new();

    /// <summary>The lock of hair a point of the hair mesh hangs from (HairAtVertex): its circle there, as AddTargets
    /// makes hair's.</summary>
    internal bool HairTarget(nint actor, int vertex, Vector3 camera, out Target target) {
        target = default;
        return LooseChains.HairZone >= 0 && looseChains.HairAtVertex(actor, vertex, out var key, out var along) && HairTargetOn(actor, key, along, camera, out target);
    }

    /// <summary>Hair's circle on that lock (by its tip bone), that far along it - as it is now.</summary>
    internal bool HairTargetOn(nint actor, string key, float along, Vector3 camera, out Target target) {
        target = default;
        if(LooseChains.HairZone < 0) return false;
        hairAimTargets.Clear();
        AddTargets(actor, camera, hairAimTargets, aimedHair: (key, along));
        var found = hairAimTargets.FindIndex(t => t.Zone == LooseChains.HairZone);
        if(found < 0) return false;
        target = hairAimTargets[found];
        return true;
    }

    private (string Key, float Along, Vector3 At, Vector3 Dir, float Lever)? HairForCircle(nint actor, Vector3 camera,
        float radius, bool held, (string Key, float Along)? aimedHair) {
        if(HairRefused(actor)) return null;
        if(aimedHair is { } aim) looseChains.AimHair((actor, aim.Key, aim.Along));
        try {
            return looseChains.HairSpot(actor, camera, radius, held, out var key, out var along, out var at, out var dir, out var lever)
                ? (key, along, at, dir, lever) : null;
        } finally {
            if(aimedHair.HasValue) looseChains.AimHair(null);
        }
    }

    private IReadOnlyList<Vector3>? LineForCircles(nint actor, ZoneDef zone) {
        if(looseChains.CircleLine(actor, zone) is not { } line) {
            SayLooseCircles(zone, 0);
            return null;
        }
        // (the tail: only where one's drawn - not tail bones with no tail on them, a tail a mod hides. A hand
        // on it already keeps it)
        return zone.Kind == ZoneKind.Tail && !HasTailMesh(actor) && !looseChains.HandOnTail(actor) ? null : line;
    }

    private void SayLooseCircles(ZoneDef zone, int count) {
        if(!looseChains.FirstLog($"circle {zone.Name}")) return;
        if(count == 0) Log.Debug($"[zones] {new OurText(zone.Name)}: none of its bones found - no circle");
        else Log.Debug($"[zones] {new OurText(zone.Name)}: {count} circles");
    }

    internal void AddTargets(nint actor, Vector3 camera, List<Target> into, int? heldZone = null, (string Key, float Along)? aimedHair = null) {
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
        var body = BodyFor(actor);
        try {
            if(!ModelPoint(actor, body, "j_kosi", out var pelvis) || !ModelPoint(actor, body, "j_sebo_a", out var waist) ||
                !ModelPoint(actor, body, "j_sebo_b", out var chest) || !ModelPoint(actor, body, "j_sebo_c", out var upperChest) ||
                !ModelPoint(actor, body, "j_asi_a_l", out var hipL) || !ModelPoint(actor, body, "j_asi_a_r", out var hipR) ||
                !ModelPoint(actor, body, "j_asi_b_l", out var kneeL) || !ModelPoint(actor, body, "j_asi_b_r", out var kneeR)) return;
            // how big the character is, from the length of the thigh (doesn't change with the pose)
            var size = Math.Clamp((Vector3.Distance(hipL, kneeL) + Vector3.Distance(hipR, kneeR)) / 2 / ThighLength * rootScale.Y, 0.3f, 3f);
            // (too far from the camera for any of their circles - AddCircle's own limit, and the 2.5 m a part could be from
            // the hips: none worked out, only to be thrown away)
            if(!heldZone.HasValue && Vector3.Distance(camera, rootAt + Vector3.Transform(pelvis * rootScale, rootTurn)) >
                (config.MaxDistance + 2.5f) * Math.Max(0.6f, size)) return;
            // the body's own directions, so circles stay on the right side however it's posed
            var up = SafeNormal(upperChest - pelvis, Vector3.UnitY);
            var left = SafeNormal(hipL - hipR, Vector3.UnitX);
            var forward = SafeNormal(Vector3.Cross(left, up), Vector3.UnitZ);
            var chestUp = SafeNormal(upperChest - chest, up);
            var chestForward = forward;
            if(ModelPoint(actor, body, "j_mune_l", out var muneL) && ModelPoint(actor, body, "j_mune_r", out var muneR))
                chestForward = SafeNormal(Vector3.Cross(SafeNormal(muneL - muneR, left), chestUp), forward);
            // (near enough for a circle - a part that's looked for: anywhere)
            bool InReach(Vector3 world) => heldZone.HasValue || Vector3.Distance(camera, world) <= config.MaxDistance * Math.Max(0.6f, size);
            void AddCircle(int z, ZoneDef zone, Vector3 centre, Vector3 outward, Vector3 spin, Vector3 slapWay, float alongAt = float.NaN, float lever = 0, string? hairLock = null, (Vector3 At, float Radius)? ball = null) {
                var world = rootAt + Vector3.Transform(centre * rootScale, rootTurn);
                // (measured: the circle is the ball itself, the part's spot its front on the skin - where a hand goes)
                var round = ball is { } b ? rootAt + Vector3.Transform(b.At * rootScale, rootTurn) : world;
                var radius = ball is { } r ? r.Radius * rootScale.Y : zone.Radius * size;
                if(!InReach(world)) return;
                // the circle's size on screen: its radius, side-on to the camera. Off the screen (behind the camera,
                // first person): no circle - the mouse's pick skips it, but a part looked for (held, grabbed) is still
                // found where it is
                Vector2 screen = default;
                var pixels = 0f;
                if(GameGui.WorldToScreen(round, out var projected)) {
                    var view = SafeNormal(round - camera, Vector3.UnitZ);
                    var side = SafeNormal(Vector3.Cross(view, Vector3.UnitY), Vector3.UnitX);
                    if(GameGui.WorldToScreen(round + side * radius, out var edge)) {
                        screen = projected;
                        pixels = Math.Clamp(Vector2.Distance(projected, edge), 6f, 400f);
                    }
                }
                if(!heldZone.HasValue && pixels <= 0f) return;
                into.Add(new Target(actor, z, world, screen, pixels, outward, spin, size, rootTurn, rootScale, slapWay, up, alongAt, lever, hairLock));
            }
            for(var z = 0; z < ZoneDef.All.Length; z++) {
                var zone = ZoneDef.All[z];
                if(heldZone.HasValue ? z != heldZone.Value : !config.ZoneOn(zone.Kind)) continue;
                if(LalaOff(zone.Kind) && LalaGuard(actor)) continue;
                if(zone.Kind is ZoneKind.Skin or ZoneKind.Hand) continue;   // (by the skin itself, no circle)
                if(zone.Kind == ZoneKind.Hair) {
                    // hair: one circle, on the lock nearest the mouse where it's nearest (everything: on the lock being
                    // pulled - where a hand on it is looked for). Their hair set not to be grabbed: none
                    if(HairForCircle(actor, camera, zone.Radius * size, heldZone.HasValue, aimedHair) is { } hair)
                        AddCircle(z, zone, hair.At, hair.Dir, hair.Dir, Vector3.Zero, hair.Along, hair.Lever, hair.Key);
                    continue;
                }
                if(zone.Chains != null) {
                    // one circle, near the tip of the first chain the skeleton has (the erect one; the flaccid one if
                    // there's no erect one) - the other chain's bones sit somewhere you can't see; grabbing bends both
                    var loose = zone.Kind is ZoneKind.Ears or ZoneKind.Tail;   // (ears in the face's skeleton; the tail's in the body's)
                    if(loose) {
                        // an ear / the tail: a circle on each of its bones (near each one's end), so it can be taken
                        // anywhere along it
                        if(LineForCircles(actor, zone) is not { } line) continue;
                        var total = 0f;
                        for(var k = 1; k < line.Count; k++) total += Vector3.Distance(line[k - 1], line[k]);
                        if(total < 1e-4f) continue;
                        var sofar = 0f;
                        for(var k = 1; k < line.Count; k++) {
                            var piece = Vector3.Distance(line[k - 1], line[k]);
                            var share = line.Count == 2 ? 0.7f : 0.8f;   // (a single-bone ear: a bit in from its tip)
                            var at = sofar + piece * share;
                            var dirHere = SafeNormal(line[k] - line[k - 1], forward);
                            AddCircle(z, zone, line[k - 1] + dirHere * piece * share, dirHere, dirHere, Vector3.Zero, at / total, at);
                            sofar += piece;
                        }
                        SayLooseCircles(zone, line.Count - 1);
                        continue;
                    }
                    var placed = false;
                    foreach(var chain in zone.Chains) {
                        Vector3 chainBase, chainTip;
                        if(!ModelPoint(actor, body, chain[0], out chainBase) || !ModelPoint(actor, body, chain[^1], out chainTip)) continue;
                        var along = SafeNormal(chainTip - chainBase, forward);
                        AddCircle(z, zone, Vector3.Lerp(chainBase, chainTip, 0.85f), along, along, Vector3.Zero);
                        placed = true;
                        break;
                    }
                    _ = placed;
                    continue;
                }
                Vector3 centre, outward, spin;
                var slapWay = Vector3.Zero;
                switch(zone.Kind) {
                    case ZoneKind.Butt:
                        if(!ModelPoint(actor, body, zone.Bone, out var cheek)) continue;
                        outward = -forward;
                        centre = cheek + outward * 0.06f * size - up * 0.01f * size;
                        spin = outward;
                        // a butt slap: from the outside of the cheek in - into the body and toward the middle
                        var toMiddle = zone.Bone.EndsWith("_l", StringComparison.Ordinal) ? -left : left;
                        slapWay = SafeNormal(-outward + toMiddle * 0.6f, -outward);
                        break;
                    case ZoneKind.Breasts:
                        if(!ModelPoint(actor, body, zone.Bone, out var breast)) continue;
                        outward = chestForward;
                        centre = breast + outward * 0.08f * size - chestUp * 0.01f * size;
                        spin = outward;
                        break;
                    case ZoneKind.Balls:
                        if(!ModelPoint(actor, body, zone.Bone, out var ball)) continue;
                        outward = SafeNormal(forward - up, forward);
                        centre = ball + outward * 0.025f * size - up * 0.015f * size;
                        spin = up;
                        break;
                    case ZoneKind.Belly:
                        outward = forward;
                        centre = waist + forward * 0.11f * size - up * 0.03f * size;
                        spin = up;
                        break;
                    default:
                        var leftSide = zone.Bone.EndsWith("_l", StringComparison.Ordinal);
                        var hip = leftSide ? hipL : hipR;
                        var knee = leftSide ? kneeL : kneeR;
                        outward = forward;
                        centre = Vector3.Lerp(hip, knee, 0.35f) + forward * 0.06f * size;
                        spin = SafeNormal(knee - hip, -up);
                        break;
                }
                (Vector3 At, float Radius)? asMeasured = null;
                // (measured only for those near enough: a crowd further off would take the few places there are)
                if(zone.Kind is ZoneKind.Butt or ZoneKind.Breasts or ZoneKind.Balls && InReach(rootAt + Vector3.Transform(centre * rootScale, rootTurn)) &&
                   MeasuredBall(actor, zone, out var itsBall, out var itsFront)) { asMeasured = itsBall; centre = itsFront; }
                AddCircle(z, zone, centre, outward, spin, slapWay, ball: asMeasured);
            }
        } finally { DropUnused(actor, body); }
    }

    private void DropUnused(nint actor, Body body) {
        // nothing touched it: don't keep it - unless it's still in use: Customize+ measured on it (your own, while
        // your hands hold someone else - dropped, its measuring was lost every frame the key was held, and your
        // profile's arm turns came back)
        foreach(var spring in body.Springs) if(spring != null) return;
        var hands = holds.ActingNow.Hands;
        if(pressed() != actor && hands[0]?.Actor != actor && hands[1]?.Actor != actor && !holds.ByPair(actor) &&
            !Follows(actor) && body.Pre == null) bodies.Remove(actor);
    }
}
