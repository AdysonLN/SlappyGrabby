using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The toy remote's bone-update side (RemoteToy.cs): each buzzing one's toys on their body - Slappy's own models on
// stand-ins of their own (the vibrator is the test toy's model, the plug, penis ring and nipple clamps the leash types'
// with their chains left out), shaking with how strong they are; an own item's own bones shaken instead; and the body
// with it: the flesh quivering, the body trembling (the DPS reactions' springs - React.cs, Jiggle.cs), moans and the
// face on the stronger moments.
public sealed partial class Plugin {
    private static readonly nint[] RemoteToySlots = { 50, 51, 52, 53 };
    private static bool RemoteToySlot(nint leashed) => leashed >= 50 && leashed <= 53;
    private bool remoteToyBroken;                   // (it failed once: off till a reload - the rest of the bone update goes on)
    private readonly Random toyRandom = new();      // (the bone update's own)

    private sealed class ToyShake { public double NextQuiver, NextTremble, NextMoan, NextFace; public float MostWas; }
    private readonly Dictionary<nint, ToyShake> toyShakes = new();
    private readonly Dictionary<(nint Pose, int Index), Written> ownToyWritten = new();
    private readonly HashSet<(nint Actor, nint Slot)> toyStandInsAsked = new();   // (asked for, not drawn yet)
    private double toyStandInAskedAt = -10;

    /// <summary>(The bone update, with the DPS) every buzzing one's toys and how they take them.</summary>
    private void ApplyRemoteToys() {
        // (your phone where your hand has it this frame - the remote's screen is drawn on it)
        remotePhoneAt = SelfActor() is { } me && phonePlaced.TryGetValue(me.Address, out var phone) && Root(me.Address, out _, out _, out var meScale)
            ? new RemotePhoneAt { At = phone.At, Turn = phone.Turn, Size = Math.Clamp(PhoneSizeOf(me.Address), 0.4f, 3f) * meScale.Y } : null;
        var runs = toyRuns;
        if(!config.Enabled || remoteToyBroken || runs.Length == 0) { if(toyShakes.Count > 0) toyShakes.Clear(); return; }
        var now = clock.Elapsed.TotalSeconds;
        try {
            foreach(var run in runs) {
                if(!ObjectAlive(run.Receiver) || DrawnLalafell(run.Receiver)) continue;
                for(var i = 0; i < RemoteToyCount; i++) {
                    if(run.Gear[i] is not { On: true } gear) continue;
                    if(gear.Own) { ShakeOwnItem(run.Receiver, run.OwnBones[i], run.Felt[i]); continue; }
                    switch(i) {
                        // (a real DPS in that spot: it has it - the toy's out of the way, the opening the shaft's)
                        case RemoteVibe when !SpotTaken(run.Receiver, Math.Clamp(gear.Spot, 0, 1)): PlaceVibrator(run.Receiver, gear, run.Felt[i]); break;
                        case RemotePlug when !SpotTaken(run.Receiver, 1): PlacePlugToy(run.Receiver, gear, run.Felt[i]); break;
                        case RemoteRing: PlaceRingToy(run.Receiver, gear, run.Felt[i]); break;
                    }   // (the clamps: after the jiggle - ApplyRemoteClamps)
                }
                ToyReact(run, now);
            }
        } catch(Exception ex) {
            remoteToyBroken = true;
            Log.Error(ex, "Slappy & Grabby toy remote (bone update) failed - switched off till the plugin's reloaded.");
        }
        if(toyShakes.Count > 0) foreach(var who in new List<nint>(toyShakes.Keys)) if(!Array.Exists(runs, r => r.Receiver == who)) toyShakes.Remove(who);
        if(ownToyWritten.Count > 1024) ownToyWritten.Clear();
    }

    /// <summary>(The bone update, after the jiggle) the nipple clamps - on the nipples where the jiggle's left them.</summary>
    private void ApplyRemoteClamps() {
        var runs = toyRuns;
        if(!config.Enabled || remoteToyBroken || runs.Length == 0) return;
        try {
            foreach(var run in runs)
                if(run.Gear[RemoteClamps] is { On: true, Own: false } gear && ObjectAlive(run.Receiver) && !DrawnLalafell(run.Receiver))
                    PlaceClampsToy(run.Receiver, gear, run.Felt[RemoteClamps]);
        } catch(Exception ex) {
            remoteToyBroken = true;
            Log.Error(ex, "Slappy & Grabby toy remote (clamps) failed - switched off till the plugin's reloaded.");
        }
    }

    /// <summary>A real DPS in this one's pussy (0) or butthole (1) now - a pair's shaft, or your test toy in yours.</summary>
    private bool SpotTaken(nint actor, int which) {
        foreach(var a in dpsNow) if(a.Which == which && (a.On == actor || DrawnAs(a.On) == actor)) return true;
        return dpsPropShown == which && SelfActor() is { } me && me.Address == actor;
    }

    /// <summary>A buzz: a little way off where it sits, a different way each frame.</summary>
    private Vector3 ToyBuzz(float felt, float size) =>
        new Vector3(toyRandom.NextSingle() * 2 - 1, toyRandom.NextSingle() * 2 - 1, toyRandom.NextSingle() * 2 - 1) * (0.0016f * Math.Clamp(felt, 0f, 1f) * size);

    /// <summary>The leash skin nearest a colour (the metal of the plug, the ring, the clamps).</summary>
    private static string ToySkinFor(Vector3 colour) {
        var best = "silver";
        var far = float.MaxValue;
        foreach(var (id, _, swatch) in LeashSkins) {
            if(id == LeashSkinClassic) continue;
            var d = Vector3.DistanceSquared(swatch, colour);
            if(d < far) { far = d; best = id; }
        }
        return best;
    }

    /// <summary>The toy's stand-in on this one - null pose until it's made and drawn.</summary>
    private unsafe nint ToyStandIn(nint actor, int kind, string look, out hkaPose* pose, out Skeleton* skeleton) {
        pose = null;
        skeleton = null;
        var key = (actor, RemoteToySlots[kind]);
        var prop = LeashActorOf(actor, RemoteToySlots[kind]);
        if(prop == 0 && !toyStandInsAsked.Contains(key)) {
            // (made one at a time, each once the one before is drawn: several made at once loaded each other's models - a
            // whole leash drawn for each toy, the phone drawn as a plug)
            var now = clock.Elapsed.TotalSeconds;
            toyStandInsAsked.RemoveWhere(k => LeashActorOf(k.Actor, k.Slot) != 0 || now - toyStandInAskedAt > 5);
            var phoneComing = phoneUp && SelfActor() is { } me && LeashActorOf(me.Address, PhoneSlot) == 0;
            if(toyStandInsAsked.Count > 0 || phoneComing || now - toyStandInAskedAt < 0.5) return 0;
            toyStandInsAsked.Add(key);
            toyStandInAskedAt = now;
        }
        WantLeashActor(actor, RemoteToySlots[kind], look);
        if(prop == 0) return 0;
        pose = MinionPose(prop, out skeleton);
        if(pose == null || skeleton == null) return 0;
        if(((GameObjectStruct*)prop)->DrawObject is var shown && shown != null && !shown->IsVisible) shown->IsVisible = true;
        return prop;
    }

    /// <summary>A stand-in's bone put where it goes (world) - <paramref name="scale"/> its real size.</summary>
    private static unsafe bool PutToyBone(hkaPose* pose, Skeleton* skeleton, int index, Vector3 at, Quaternion turn, Vector3 scale) {
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return false;
        var root = skeleton->Transform;
        var rootAt = (Vector3)root.Position;
        Quaternion rootTurn = root.Rotation;
        var rootScale = MathF.Max(root.Scale.Y, 0.01f);
        var toModel = Quaternion.Inverse(rootTurn);
        var t = Vector3.Transform(at - rootAt, toModel) / rootScale;
        var q = Quaternion.Normalize(toModel * turn);
        if(!float.IsFinite(t.X + t.Y + t.Z) || !float.IsFinite(q.W + q.X)) return false;
        bone->Translation.X = t.X; bone->Translation.Y = t.Y; bone->Translation.Z = t.Z; bone->Translation.W = 1;
        bone->Rotation.X = q.X; bone->Rotation.Y = q.Y; bone->Rotation.Z = q.Z; bone->Rotation.W = q.W;
        bone->Scale.X = scale.X / rootScale; bone->Scale.Y = scale.Y / rootScale; bone->Scale.Z = scale.Z / rootScale; bone->Scale.W = 1;
        return true;
    }

    /// <summary>The rest of a leash type's bones (its chain, its handle) out of sight where the toy is.</summary>
    private static unsafe void HideToyBones(hkaPose* pose, Skeleton* skeleton, int from, Vector3 at, Quaternion turn) {
        for(var k = from; k < LeashBones; k++) PutToyBone(pose, skeleton, LeashBone(pose, $"j_leash_{k:00}"), at, turn, new Vector3(0.0001f));
    }

    // ---- the vibrator: the test toy's model, laid along the spot's way in and bent into it as the test toy is

    private unsafe void PlaceVibrator(nint actor, RemoteToyGear gear, float felt) {
        if(!Root(actor, out _, out var bodyTurn, out var bodyScale)) return;
        var which = Math.Clamp(gear.Spot, 0, 1);
        var hole = DpsHoleFor(actor, which) is { Set: true } set ? set : DpsDefault(which);
        if(!DpsHoleWorld(actor, which, hole, out var entry, out var way, out var midAt, out var insideAt)) return;
        var prop = ToyStandIn(actor, RemoteVibe, LookKey(DpsPropType, "silver", gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var size = Math.Clamp(MathF.Max(bodyScale.Y, 0.3f) * Math.Clamp(gear.Size, 0.3f, 3f) * 0.85f, 0.2f, 4f);
        const int J = DpsPropJointCount;
        var rest = DpsPropJoints;
        way = SafeNormal(way, Vector3.UnitZ);
        var bodyUp = Vector3.Transform(Vector3.UnitY, bodyTurn);
        var bodyFront = Vector3.Transform(Vector3.UnitZ, bodyTurn);
        // (laid along it the same way round every time: its top toward the head - the front for the pussy, the back for the butthole)
        var axis = Vector3.Normalize(DpsPropTip);
        var lie = FromTo(axis, way);
        var wantUp = MathF.Abs(Vector3.Dot(way, bodyUp)) > 0.7f ? (which == 1 ? -bodyFront : bodyFront) : bodyUp;
        wantUp -= way * Vector3.Dot(wantUp, way);
        var modelUp = Vector3.Transform(Vector3.Normalize(Vector3.UnitY - axis * Vector3.Dot(Vector3.UnitY, axis)), lie);
        if(wantUp.LengthSquared() > 1e-8f) {
            wantUp = Vector3.Normalize(wantUp);
            lie = Quaternion.CreateFromAxisAngle(way, MathF.Atan2(Vector3.Dot(way, Vector3.Cross(modelUp, wantUp)), Vector3.Dot(modelUp, wantUp))) * lie;
        }
        // (a little wobble round itself with the buzz)
        var baseTurn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(way, (toyRandom.NextSingle() * 2 - 1) * 0.05f * felt) * lie);
        var depth = -0.02f * size + Math.Clamp(gear.Depth, 0f, 1f) * 0.13f * size;
        var baseAt = entry + way * depth + ToyBuzz(felt, size) - Vector3.Transform(DpsPropTip * size, baseTurn);
        var points = new Vector3[J];
        var turns = new Quaternion[J];
        var shrink = new float[J];
        for(var i = 0; i < J; i++) { points[i] = baseAt + Vector3.Transform(rest[i] * size, baseTurn); turns[i] = baseTurn; shrink[i] = 1; }
        var tipAt = baseAt + Vector3.Transform(DpsPropTip * size, baseTurn);
        // the bend: as the test toy's (DpsProp.cs) - along the way in, what's past the point pushed into itself
        var along = new float[J];
        for(var i = 1; i < J; i++) along[i] = along[i - 1] + Vector3.Distance(points[i], points[i - 1]);
        var tip = Vector3.Distance(tipAt, points[J - 1]);
        var length = along[J - 1] + tip;
        var far = Vector3.Distance(entry, points[0]);
        if(length > 0.01f && far > 1e-4f && float.IsFinite(far)) {
            var weight = SmoothStep(Math.Clamp((2.2f * length - far) / (0.95f * length), 0f, 1f));
            HoleNote(actor, which, length - far, weight, 1f);
            var line = new[] { points[0], entry, midAt, insideAt };
            var room = far + Vector3.Distance(midAt, entry);
            float Pushed(float s) => s <= room ? s : s + (room + (s - room) * DpsPastStop - s) * weight;
            for(var i = 0; i < J && weight > 0.001f; i++) {
                var end = i < J - 1 ? along[i + 1] : along[i] + tip;
                var now = (i < J - 1 ? points[i + 1] : tipAt) - points[i];
                var want = DpsPath(line, length * 0.22f, Pushed(end)) - points[i];
                if(now.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) continue;
                var bend = Quaternion.Slerp(Quaternion.Identity, FromTo(now, want), weight);
                for(var j = i + 1; j < J; j++) points[j] = points[i] + Vector3.Transform(points[j] - points[i], bend);
                tipAt = points[i] + Vector3.Transform(tipAt - points[i], bend);
                for(var j = i; j < J; j++) turns[j] = Quaternion.Normalize(bend * turns[j]);
                var span = end - along[i];
                if(span < 1e-5f || end <= room) continue;
                var kept = Math.Clamp((Pushed(end) - Pushed(along[i])) / span, 0.02f, 1f);
                var slide = ((i < J - 1 ? points[i + 1] : tipAt) - points[i]) * (kept - 1);
                for(var j = i + 1; j < J; j++) points[j] += slide;
                tipAt += slide;
                shrink[i] = MathF.Max(kept, DpsSmallest);
            }
        }
        PlaceStandIn(prop, skeleton, baseAt, 2f);
        for(var k = 0; k <= J; k++) {
            var index = LeashBone(pose, $"j_leash_{k:00}");
            if(index < 0) return;
            var i = Math.Max(k - 1, 0);
            var jointTurn = k == 0 ? baseTurn : turns[i];
            var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
            var grow = size * (k == 0 ? 1f : shrink[i]);
            var world = points[i] + Vector3.Transform((boneRest - rest[i]) * grow, jointTurn);
            if(!PutToyBone(pose, skeleton, index, world, Quaternion.Normalize(jointTurn * boneRestTurn), new Vector3(grow))) return;
        }
        HideToyBones(pose, skeleton, J + 1, baseAt, baseTurn);   // (any bones past its own: out of sight)
    }

    // ---- the plug: the leash's plug, its chain left out

    private unsafe void PlacePlugToy(nint actor, RemoteToyGear gear, float felt) {
        if(!PlugPoint(actor, out var point, out var outWay, out var leftWay)) return;
        var prop = ToyStandIn(actor, RemotePlug, LookKey("plug", ToySkinFor(gear.Color), gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var size = Math.Clamp(LeashBodyScale(actor) * Math.Clamp(gear.Size, 0.3f, 3f), 0.1f, 4f);
        var turn = Basis(leftWay, Vector3.Cross(outWay, leftWay), outWay);
        var eye = point + outWay * (PlugEyeOut * size) + ToyBuzz(felt, size);
        PlaceStandIn(prop, skeleton, eye, 2f);
        if(!PutToyBone(pose, skeleton, LeashBone(pose, "j_leash_00"), eye - outWay * (LeashLink * size), turn, new Vector3(size))) return;
        HideToyBones(pose, skeleton, 1, eye, turn);
        HoleNote(actor, 1, 0.03f * size, 1f, 1.3f);   // (the butthole round it)
    }

    // ---- the penis ring: the leash's ring round the shaft, its chain left out

    private unsafe void PlaceRingToy(nint actor, RemoteToyGear gear, float felt) {
        // (a penis drawn only - the bones are there without one: ShaftRing gave the crotch, a ring on the mound)
        if(PenisShown(actor) != true) return;
        if(!ShaftRing(actor, out var point, out var shaft)) return;
        var prop = ToyStandIn(actor, RemoteRing, LookKey("cockring", ToySkinFor(gear.Color), gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var size = Math.Clamp(LeashBodyScale(actor) * Math.Clamp(gear.Size, 0.3f, 3f), 0.1f, 4f);
        var rim = SafeNormal(-Vector3.UnitY - shaft * Vector3.Dot(-Vector3.UnitY, shaft), SafeNormal(Vector3.Cross(shaft, Vector3.UnitY), Vector3.UnitX));
        var across = SafeNormal(Vector3.Cross(shaft, rim), Vector3.UnitX);
        var turn = Basis(across, Vector3.Cross(rim, across), rim);
        var eye = point + rim * (RingEyeOut * size) + ToyBuzz(felt, size);
        PlaceStandIn(prop, skeleton, eye, 2f);
        if(!PutToyBone(pose, skeleton, LeashBone(pose, "j_leash_00"), eye - rim * (LeashLink * size), turn, new Vector3(size))) return;
        HideToyBones(pose, skeleton, 1, eye, turn);
    }

    // ---- the nipple clamps: the nipple chain's clamps and the chain between them (0-1-2 and 3-4-5 to the join at 6),
    // its leash left out

    private unsafe void PlaceClampsToy(nint actor, RemoteToyGear gear, float felt) {
        if(!ToyNipple(actor, 0, out var left, out var leftOut) || !ToyNipple(actor, 1, out var right, out var rightOut) || !Root(actor, out _, out var bodyTurn, out _)) return;
        var prop = ToyStandIn(actor, RemoteClamps, LookKey("nipple", ToySkinFor(gear.Color), gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var size = Math.Clamp(LeashBodyScale(actor) * Math.Clamp(gear.Size, 0.3f, 3f), 0.1f, 4f);
        var up = Vector3.Transform(Vector3.UnitY, bodyTurn);
        var front = Vector3.Transform(Vector3.UnitZ, bodyTurn);
        left += ToyBuzz(felt, size);
        right += ToyBuzz(felt, size);
        // (the chain hanging between them in a V - as long as a few links)
        var half = Vector3.Distance(left, right) * 0.5f;
        var reach = 1.8f * LeashLink * size;
        var drop = MathF.Sqrt(MathF.Max(reach * reach - half * half, 0.0004f));
        var join = (left + right) * 0.5f - up * drop + front * 0.01f * size;
        var at = new Vector3[7];
        at[0] = left; at[3] = right; at[6] = join;
        for(var n = 1; n <= 2; n++) {
            var sag = up * (0.012f * size * MathF.Sin(MathF.PI * n / 3f));
            at[n] = Vector3.Lerp(left, join, n / 3f) - sag;
            at[3 + n] = Vector3.Lerp(right, join, n / 3f) - sag;
        }
        int[] next = { 1, 2, 6, 4, 5, 6 };
        PlaceStandIn(prop, skeleton, join, 2f);
        for(var i = 0; i < 6; i++) {
            var to = at[next[i]] - at[i];
            var dir = SafeNormal(to, -up);
            var facing = i == 0 ? leftOut : i == 3 ? rightOut : front;
            var side0 = SafeNormal(Vector3.Cross(facing, dir), SafeNormal(Vector3.Cross(Vector3.UnitY, dir), Vector3.UnitX));
            var turn = Basis(side0, Vector3.Cross(dir, side0), dir);
            if(!PutToyBone(pose, skeleton, LeashBone(pose, $"j_leash_{i:00}"), at[i], turn, new Vector3(size, size, MathF.Max(to.Length() / LeashLink, 0.05f)))) return;
        }
        HideToyBones(pose, skeleton, 6, join, Basis(Vector3.Transform(Vector3.UnitX, bodyTurn), up, front));
    }

    private readonly Dictionary<nint, (SkinCloud Cloud, Vector3 Tip)> toyNippleRest = new();

    /// <summary>A clamp's place (world: 0 left, 1 right): the breast's tip on its skin - its most forward point at rest (the
    /// nipple), where it is now. (The breast bones' tip sits inside the breast.) No skin read yet: the bones'.</summary>
    private bool ToyNipple(nint actor, int side, out Vector3 point, out Vector3 outWay) {
        if(MeasuredNipple(actor, side, 0.002f, out point, out outWay)) return true;   // (measured: there)
        RequestSkin(actor);
        if(skins.TryGetValue(actor, out var cloud) && cloud.Done) {
            if(!toyNippleRest.TryGetValue(actor, out var known) || known.Cloud != cloud) {
                var best = float.MinValue;
                var rest = Vector3.Zero;
                foreach(var v in cloud.Vertices)
                    if(v.Kind == ZoneKind.Breasts && v.PartBone.EndsWith("_l", StringComparison.Ordinal) && v.Rest.Z > best) { best = v.Rest.Z; rest = v.Rest; }
                if(toyNippleRest.Count > 128) toyNippleRest.Clear();
                toyNippleRest[actor] = known = (cloud, rest);
            }
            if(known.Tip != Vector3.Zero && NippleSpotNow(actor, known.Tip, side, out point, out outWay, 0.002f)) return true;
        }
        return NipplePoint(actor, side, out point, out outWay);
    }

    // ---- your own item: its own bones (any its model's weighted to that aren't the body's) shaken

    private unsafe void ShakeOwnItem(nint actor, HashSet<string>? bones, float felt) {
        if(bones == null || bones.Count == 0 || felt < 0.01f) return;
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return;
        var size = Root(actor, out _, out _, out var scale) ? MathF.Max(scale.Y, 0.3f) : 1f;
        for(var p = 0; p < skeleton->PartialSkeletonCount && p < 16; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length > 4096) continue;
            var names = pose->Skeleton->Bones;
            for(var i = 0; i < names.Length; i++) {
                var name = names[i].Name.String;
                if(name == null || !bones.Contains(name)) continue;
                // (the body's, the face's and the hair's skeletons: only bones of the item's own - not the body's, which the body moves)
                if(p <= 2 && (name.StartsWith("j_", StringComparison.Ordinal) || name.StartsWith("n_", StringComparison.Ordinal) || name.StartsWith("iv_", StringComparison.Ordinal))) continue;
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                var start = ownToyWritten.TryGetValue(((nint)pose, i), out var last) && last.Valid && Near(*bone, last.Result) ? last.Base : *bone;
                var moved = start;
                var by = ToyBuzz(felt, size) * 1.2f;
                moved.Translation.X += by.X; moved.Translation.Y += by.Y; moved.Translation.Z += by.Z;
                *bone = moved;
                ownToyWritten[((nint)pose, i)] = new Written { Valid = true, Base = start, Result = moved };
            }
        }
    }

    // ---- the body taking it

    private void ToyReact(ToyRun run, double now) {
        var actor = run.Receiver;
        if(!toyShakes.TryGetValue(actor, out var k)) toyShakes[actor] = k = new ToyShake();
        var most = run.Most;
        var surge = most - k.MostWas > 0.3f;
        k.MostWas = most;
        if(most < 0.03f) return;
        var shake = run.Shake;
        var jiggle = JiggleRunOf(actor, now);
        jiggle.Taken = true;
        var rootTurn = Root(actor, out _, out var turnNow, out _) ? turnNow : Quaternion.Identity;
        Vector3 Flat() { var a = toyRandom.NextSingle() * MathF.Tau; return new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)); }
        // the flesh: quick little shoves, all ways - a quiver
        if(now >= k.NextQuiver && shake > 0.001f) {
            k.NextQuiver = now + 0.05 + 0.05 * (1 - most);
            var way = Vector3.Transform(Flat() + Vector3.UnitY * (toyRandom.NextSingle() - 0.5f), rootTurn);
            JiggleImpact(actor, true, SafeNormal(way, Vector3.UnitY), (0.04f + 0.22f * most) * MathF.Min(shake, 2f));
        }
        // the body: trembling - small leans this way and that on the reaction's springs (body space)
        if(now >= k.NextTremble && shake > 0.001f) {
            k.NextTremble = now + 0.07 + toyRandom.NextDouble() * 0.06;
            var setting = shake;   // (its own setting - My toys' "My body trembles" - not the slaps' reaction strength)
            if(setting > 0.001f) {
                var angle = (0.35f + 1.1f * most) * setting * MathF.PI / 180f;
                var stiff = MathF.Sqrt(ReactStiff);
                var stiffHead = MathF.Sqrt(ReactStiff * 0.55f);
                jiggle.Hips.Kick(Flat() * angle * 0.6f * stiff * 1.9f, Vector3.Zero);
                jiggle.Upper.Kick(Flat() * angle * 0.5f * stiff * 1.9f, Flat() * angle * 0.4f * stiffHead * 1.7f);
            }
        }
        // a sudden one (the button, a pattern's jump): a flinch - a moan, a wince
        if(surge) {
            if(shake > 0.001f) ReactImpact(actor, jiggle, true, Vector3.Transform(Flat(), rootTurn), 0.5f + 0.5f * most);
            MoanImpact(actor, 0, 1.0f + most);   // (no partner: a remote)
            FaceDrive(actor, 0.3f + 0.6f * most, 3);
            k.NextMoan = now + 1.2;
        }
        // moans now and then while it's strong - the stronger, the more often; the face gone further with it
        if(now >= k.NextMoan && most > 0.35f) {
            k.NextMoan = now + 1.0 + toyRandom.NextDouble() * 1.6 - most * 0.5;
            MoanImpact(actor, 0, 0.4f + 1.1f * most);
        }
        if(now >= k.NextFace) {
            k.NextFace = now + 0.3;
            FaceDrive(actor, 0.2f + 0.65f * most);
        }
    }
}
