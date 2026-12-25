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
// stand-ins of their own (a G-spot vibrator, a plug, a shaft ring, nipple clamps - ToyModels/build_toys.py), shaking with how strong they are; an own item's own bones shaken instead; and the body
// with it: the flesh quivering, the body trembling (the DPS reactions' springs - React.cs, Jiggle.cs), moans and the
// face on the stronger moments.
public sealed partial class Plugin {
    private static readonly nint[] RemoteToySlots = { 50, 51, 52, 53 };
    internal static bool RemoteToySlot(nint leashed) => leashed >= 50 && leashed <= 53;
    private readonly Retries<(nint Who, int Toy)> remoteToyRests = new();   // (one toy that failed: left out for a while, the others go on. RemoteToyCount: how they take them)
    private readonly Random toyRandom = new();      // (the bone update's own)

    internal sealed class ToyShake { public double NextQuiver, NextTremble, NextMoan, NextFace; public float MostWas; }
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
        // (anyone no toy's on any more: their reactions' timers dropped - but not one a wand's on: ToyBox.cs WandReactions)
        if(!config.Enabled || runs.Length == 0) {
            if(toyShakes.Count > 0) foreach(var who in new List<nint>(toyShakes.Keys)) if(!wandOn.Contains(who)) toyShakes.Remove(who);
            return;
        }
        var now = clock.Elapsed.TotalSeconds;
        foreach(var run in runs) {
            if(!ObjectAlive(run.Receiver) || DrawnLalafell(run.Receiver)) continue;
            for(var i = 0; i < RemoteToyCount; i++) {
                if(run.Gear[i] is not { On: true } gear || remoteToyRests.Rests((run.Receiver, i), now)) continue;
                try {
                    if(run.Felt[i] > 0.02f) VibeSound((run.Receiver, i), ActorAt(run.Receiver) + Vector3.UnitY * 0.9f, run.Felt[i], run.Receiver);
                    if(gear.Own) { ShakeOwnItem(run.Receiver, run.OwnBones[i], run.Felt[i]); continue; }
                    switch(i) {
                        // (a real DPS in that spot: it has it - the toy's out of the way, the opening the shaft's)
                        case RemoteVibe when !SpotTaken(run.Receiver, Math.Clamp(gear.Spot, 0, 1)): PlaceVibrator(run.Receiver, gear, run.Felt[i]); break;
                        case RemotePlug when !SpotTaken(run.Receiver, 1): PlacePlugToy(run.Receiver, gear, run.Felt[i]); break;
                        case RemoteRing: PlaceRingToy(run.Receiver, gear, run.Felt[i]); break;
                    }   // (the clamps: after the jiggle - ApplyRemoteClamps)
                } catch(Exception ex) { RemoteToyFailed(run.Receiver, i, ex); }
            }
            ToyReactAlone(run, now);
        }
        if(toyShakes.Count > 0) foreach(var who in new List<nint>(toyShakes.Keys)) if(!Array.Exists(runs, r => r.Receiver == who) && !wandOn.Contains(who)) toyShakes.Remove(who);
        if(ownToyWritten.Count > 1024) ownToyWritten.Clear();
    }

    /// <summary>(The bone update, after the jiggle) the nipple clamps - on the nipples where the jiggle's left them.</summary>
    private void ApplyRemoteClamps() {
        var runs = toyRuns;
        if(!config.Enabled || runs.Length == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        foreach(var run in runs) {
            if(run.Gear[RemoteClamps] is not { On: true, Own: false } gear || remoteToyRests.Rests((run.Receiver, RemoteClamps), now) || !ObjectAlive(run.Receiver) || DrawnLalafell(run.Receiver)) continue;
            try { PlaceClampsToy(run.Receiver, gear, run.Felt[RemoteClamps]); } catch(Exception ex) { RemoteToyFailed(run.Receiver, RemoteClamps, ex); }
        }
    }

    /// <summary>One's reaction - the toy remote's toys', a wand's (ToyBox.cs): one that fails is left out for a while, everyone's toys stay.</summary>
    private void ToyReactAlone(ToyRun run, double now) {
        if(remoteToyRests.Rests((run.Receiver, RemoteToyCount), now)) return;
        try { ToyReact(run, now); } catch(Exception ex) { RemoteToyFailed(run.Receiver, RemoteToyCount, ex); }
    }

    private void RemoteToyFailed(nint who, int toy, Exception ex) =>
        Log.Error(ex, $"[toy remote] {(toy < RemoteModelTypes.Length ? RemoteModelTypes[toy] : "a reaction")} on one failed, left out for {remoteToyRests.Failed((who, toy), clock.Elapsed.TotalSeconds):0} s");

    /// <summary>A real DPS in this one's pussy (0) or butthole (1) now - a pair's shaft, or your test toy in yours.</summary>
    private bool SpotTaken(nint actor, int which) {
        foreach(var a in dpsNow) if(a.Which == which && (a.On == actor || DrawnAs(a.On) == actor)) return true;
        return dpsPropShown == which && SelfActor() is { } me && me.Address == actor;
    }

    /// <summary>A buzz: a little way off where it sits, a different way each frame.</summary>
    private Vector3 ToyBuzz(float felt, float size) =>
        new Vector3(toyRandom.NextSingle() * 2 - 1, toyRandom.NextSingle() * 2 - 1, toyRandom.NextSingle() * 2 - 1) * (0.0016f * Math.Clamp(felt, 0f, 1f) * size);

    /// <summary>The leash skin nearest a colour (the metal of the plug, the ring, the clamps).</summary>
    internal static string ToySkinFor(Vector3 colour) {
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
        if(prop == 0 && !(looseWorks && config.RpLoose) && !toyStandInsAsked.Contains(key)) {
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
    internal static unsafe bool PutToyBone(hkaPose* pose, Skeleton* skeleton, int index, Vector3 at, Quaternion turn, Vector3 scale) {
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
    internal static unsafe void HideToyBones(hkaPose* pose, Skeleton* skeleton, int from, Vector3 at, Quaternion turn) {
        for(var k = from; k < LeashBones; k++) PutToyBone(pose, skeleton, LeashBone(pose, $"j_leash_{k:00}"), at, turn, new Vector3(0.0001f));
    }

    // ---- the toys' own models (ToyModels/build_toys.py rvibe / rplug / rring / rclamps): their colour, a darker one for
    // their grips and buttons' panels, polished trim, white buttons

    internal static readonly string[] RemoteModelTypes = { "rvibe", "rplug", "rring", "rclamps" };

    internal static string RemoteLook(int kind, Vector3 colour) {
        int R(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);
        var second = colour * 0.55f;
        return LookKey(RemoteModelTypes[kind], $"t{R(second.X):x2}{R(second.Y):x2}{R(second.Z):x2}", colour);
    }

    /// <summary>A bone of a toy's model put so that the model's point <paramref name="jointModel"/> is at <paramref name="at"/>
    /// (world), the model turned <paramref name="turn"/>, <paramref name="size"/> its size.</summary>
    internal static unsafe bool PutModelBone(hkaPose* pose, Skeleton* skeleton, int k, Vector3 at, Quaternion turn, Vector3 jointModel, float size) {
        var index = LeashBone(pose, $"j_leash_{k:00}");
        if(index < 0) return false;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        return PutToyBone(pose, skeleton, index, at + Vector3.Transform((boneRest - jointModel) * size, turn), Quaternion.Normalize(turn * boneRestTurn), new Vector3(size));
    }

    /// <summary>A toy's frame (model to world): its Z along <paramref name="along"/>, its Y as near <paramref name="up"/> as
    /// it can be - turned round its Z by <paramref name="spin"/> degrees.</summary>
    internal static Quaternion ToyFrame(Vector3 along, Vector3 up, float spin) {
        along = SafeNormal(along, Vector3.UnitZ);
        var u = up - along * Vector3.Dot(up, along);
        if(u.LengthSquared() < 1e-6f) u = Vector3.Cross(along, MathF.Abs(along.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
        u = Vector3.Normalize(u);
        var turn = Basis(Vector3.Cross(u, along), u, along);
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(along, spin * MathF.PI / 180f) * turn);
    }

    // ---- the vibrator: a curved G-spot one - along the spot's way in, its curve toward the front, bent into it as the
    // test toy is; its handle left out

    private static readonly Vector3[] RemoteVibeJoints = {
        new(0f, 0f, 0f), new(0f, 0f, 0.01273f), new(0f, 0f, 0.02547f), new(0f, 0f, 0.0382f), new(0f, 0f, 0.05093f), new(0f, 0f, 0.06367f),
        new(0f, 0f, 0.0764f), new(0f, 0f, 0.08913f), new(0f, 0f, 0.10187f), new(0f, 0.00008f, 0.1146f), new(0f, 0.00119f, 0.12733f),
        new(0f, 0.00358f, 0.14007f), new(0f, 0.00726f, 0.1528f), new(0f, 0.01222f, 0.16553f), new(0f, 0.01847f, 0.17827f),
    };
    private static readonly Vector3 RemoteVibeTip = new(0f, 0.026f, 0.191f);
    private const float RemoteVibeIn = 0.10f;      // (how far in at the deepest: its handle stays out)

    private unsafe void PlaceVibrator(nint actor, RemoteToyGear gear, float felt) {
        if(!Root(actor, out _, out var bodyTurn, out var bodyScale)) return;
        var which = Math.Clamp(gear.Spot, 0, 1);
        var hole = DpsHoleFor(actor, which) is { Set: true } set ? set : DpsDefault(which);
        if(!DpsHoleWorld(actor, which, hole, out var entry, out var way, out var midAt, out var insideAt)) return;
        var prop = ToyStandIn(actor, RemoteVibe, RemoteLook(RemoteVibe, gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var body = MathF.Max(bodyScale.Y, 0.3f);
        var size = Math.Clamp(body * Math.Clamp(gear.Size, 0.3f, 3f) * 0.85f, 0.2f, 4f);
        var J = RemoteVibeJoints.Length;
        var rest = RemoteVibeJoints;
        way = SafeNormal(way, Vector3.UnitZ);
        var bodyUp = Vector3.Transform(Vector3.UnitY, bodyTurn);
        var bodyFront = Vector3.Transform(Vector3.UnitZ, bodyTurn);
        // (laid along it the same way round every time: its curve toward the head - the front for the pussy, the back for the butthole)
        var wantUp = MathF.Abs(Vector3.Dot(way, bodyUp)) > 0.7f ? (which == 1 ? -bodyFront : bodyFront) : bodyUp;
        var lie = ToyFrame(way, wantUp, 0f);
        entry += Vector3.Transform(new Vector3(gear.Offset.X, gear.Offset.Y, 0f) * body, lie);
        lie = ToyFrame(way, wantUp, gear.Spin);
        // (a little wobble round itself with the buzz)
        var baseTurn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(way, (toyRandom.NextSingle() * 2 - 1) * 0.05f * felt) * lie);
        var depth = -0.005f * size + Math.Clamp(gear.Depth, 0f, 1f) * RemoteVibeIn * size + gear.Offset.Z * body;
        var baseAt = entry + way * depth + ToyBuzz(felt, size) - Vector3.Transform(new Vector3(0f, 0f, RemoteVibeTip.Z) * size, baseTurn);
        var points = new Vector3[J];
        var turns = new Quaternion[J];
        var shrink = new float[J];
        for(var i = 0; i < J; i++) { points[i] = baseAt + Vector3.Transform(rest[i] * size, baseTurn); turns[i] = baseTurn; shrink[i] = 1; }
        var tipAt = baseAt + Vector3.Transform(RemoteVibeTip * size, baseTurn);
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
                if(end <= far * 0.98f) continue;   // (the handle, out of it: left straight)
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
    }

    // ---- the plug: its flange on the butthole, the bulb in

    private const float RemotePlugFlange = 0.0086f;   // (the model: from its base's face to the flange's inside)

    private unsafe void PlacePlugToy(nint actor, RemoteToyGear gear, float felt) {
        if(!PlugPoint(actor, out var point, out var outWay, out var leftWay, moved: gear.Offset != Vector3.Zero)) return;
        var prop = ToyStandIn(actor, RemotePlug, RemoteLook(RemotePlug, gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var body = LeashBodyScale(actor);
        var size = Math.Clamp(body * Math.Clamp(gear.Size, 0.3f, 3f), 0.1f, 4f);
        var up = Vector3.Cross(outWay, leftWay);
        var frame = ToyFrame(-outWay, up, 0f);
        var turn = ToyFrame(-outWay, up, gear.Spin);
        var at = point + outWay * (RemotePlugFlange * size) + Vector3.Transform(gear.Offset * body, frame) + ToyBuzz(felt, size);
        PlaceStandIn(prop, skeleton, at, 2f);
        if(!PutModelBone(pose, skeleton, 0, at, turn, Vector3.Zero, size)) return;
        HideToyBones(pose, skeleton, 1, at, turn);
        HoleNote(actor, 1, 0.03f * size, 1f, 1.3f);   // (the butthole round it)
    }

    // ---- the shaft ring: round the shaft where its skin is now (its weights - not its bones), as thick as it is there;
    // its pod on top

    private const float RemoteRingInner = 0.0160f;   // (the model's inside)
    private const float RemoteRingAlong = 0.06f;     // (where it sits on the shaft: 0 base, 1 its last joint)

    private unsafe void PlaceRingToy(nint actor, RemoteToyGear gear, float felt) {
        // (a penis drawn only - the bones are there without one)
        if(PenisShown(actor) != true || !Root(actor, out _, out var bodyTurn, out var bodyScale)) return;
        var body = MathF.Max(bodyScale.Y, 0.3f);
        var length = ShaftLineWorld(actor, out var line, out var lineRadius) ? LineLength(line) : 0f;
        var alongShaft = Math.Clamp(RemoteRingAlong + (length > 0.02f ? gear.Offset.Z * body / length : 0f), 0f, 0.92f);
        // (measured, and not moved by hand: round it as measured - MeasuredBody.cs)
        if(!(gear.Offset == Vector3.Zero && MeasuredShaftRing(actor, RemoteRingAlong, PenisModeOf(actor) == PenisFlaccid, out var centre, out var way, out var radius)) &&
           !ShaftSkinRing(actor, alongShaft, out centre, out way, out radius)) {
            if(length > 0.02f) { LineAt(line, alongShaft * length, out centre, out way); radius = lineRadius; }
            else if(ShaftRing(actor, out centre, out way)) radius = config.PenisRadius * body;
            else return;
        }
        var prop = ToyStandIn(actor, RemoteRing, RemoteLook(RemoteRing, gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var size = Math.Clamp(radius * 1.04f / RemoteRingInner * Math.Clamp(gear.Size, 0.3f, 3f), 0.1f, 4f);
        var up = Vector3.Transform(Vector3.UnitY, bodyTurn);
        var frame = ToyFrame(way, up, 0f);
        var turn = ToyFrame(way, up, gear.Spin);
        var at = centre + Vector3.Transform(new Vector3(gear.Offset.X, gear.Offset.Y, 0f) * body, frame) + ToyBuzz(felt, size);
        PlaceStandIn(prop, skeleton, at, 2f);
        if(!PutModelBone(pose, skeleton, 0, at, turn, Vector3.Zero, size)) return;
        HideToyBones(pose, skeleton, 1, at, turn);
    }

    internal sealed class RingSkin { public SkinCloud Cloud = null!; public int Chain; public float At; public int[] Here = Array.Empty<int>(), On = Array.Empty<int>(); }
    private readonly Dictionary<nint, RingSkin> ringSkins = new();

    /// <summary>The shaft's cross-section <paramref name="along"/> it (0 base, 1 its last joint) where its skin is drawn now
    /// - its middle, the way along it, how thick (world). False: no skin read, or none there.</summary>
    private unsafe bool ShaftSkinRing(nint actor, float along, out Vector3 centre, out Vector3 way, out float radius) {
        centre = way = default;
        radius = 0f;
        var mode = PenisModeOf(actor);
        if(mode == PenisNone) return false;
        RequestSkin(actor);
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return false;
        var chain = mode == PenisFlaccid ? 1 : 0;
        if(!ringSkins.TryGetValue(actor, out var known) || known.Cloud != cloud || known.Chain != chain || MathF.Abs(known.At - along) > 0.002f) {
            if(ringSkins.Count > 16) ringSkins.Clear();
            ringSkins[actor] = known = new RingSkin { Cloud = cloud, Chain = chain, At = along, Here = RingPoints(cloud, chain, along), On = RingPoints(cloud, chain, MathF.Min(along + 0.12f, 1f)) };
        }
        if(known.Here.Length < 8 || known.On.Length < 8) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = BodyFor(actor);
        var here = new List<Vector3>(known.Here.Length);
        bool Middle(int[] picked, out Vector3 middle, List<Vector3>? keep) {
            middle = Vector3.Zero;
            var n = 0;
            foreach(var i in picked) {
                if(i < 0 || i >= cloud.Vertices.Count || !SkinPointNow(body, pose, cloud, cloud.Vertices[i], out var p, out _)) continue;
                middle += p;
                n++;
                keep?.Add(p);
            }
            if(n < 6) return false;
            middle /= n;
            return true;
        }
        if(!Middle(known.Here, out var a, here) || !Middle(known.On, out var b, null) || (b - a).LengthSquared() < 1e-8f) return false;
        var wayModel = Vector3.Normalize(b - a);
        var radii = new List<float>(here.Count);
        foreach(var p in here) { var off = p - a; radii.Add((off - wayModel * Vector3.Dot(off, wayModel)).Length()); }
        radii.Sort();
        radius = radii[radii.Count / 2] * rootScale.Y;
        centre = rootAt + Vector3.Transform(a * rootScale, rootTurn);
        way = SafeNormal(Vector3.Transform(wayModel, rootTurn), Vector3.UnitZ);
        return float.IsFinite(centre.X) && radius > 0.002f;
    }

    /// <summary>The shaft's skin points round it at a place along it (up to 64, spread out).</summary>
    internal static int[] RingPoints(SkinCloud cloud, int chain, float along) {
        var list = new List<int>();
        for(var band = 0.025f; band <= 0.1f && list.Count < 16; band += 0.025f) {
            list.Clear();
            foreach(var v in cloud.Vertices)
                if(v.Kind == ZoneKind.Penis && v.Chain == chain && float.IsFinite(v.T) && MathF.Abs(v.T - along) <= band) list.Add(v.Index);
        }
        if(list.Count <= 64) return list.ToArray();
        var thin = new int[64];
        for(var k = 0; k < 64; k++) thin[k] = list[k * list.Count / 64];
        return thin;
    }

    // ---- the nipple clamps: a clamp on each (j_leash_00 left, 01 right), a bullet hanging from each; the cord between
    // the bullets on 02..14, stretched along a curve

    private static readonly Vector3 ClampCordEnd = new(0f, -0.0338f, 0.0145f);   // (the model: a bullet's bottom)
    private const float ClampCordX = 0.1f, ClampCordStep = 0.012f;
    private const int ClampCordJoints = 13;

    private unsafe void PlaceClampsToy(nint actor, RemoteToyGear gear, float felt) {
        var nudged = gear.Offset != Vector3.Zero;   // (off the breast's front, where that was done)
        if(!ToyNipple(actor, 0, out var left, out var leftOut, nudged) || !ToyNipple(actor, 1, out var right, out var rightOut, nudged) || !Root(actor, out _, out var bodyTurn, out _)) return;
        var prop = ToyStandIn(actor, RemoteClamps, RemoteLook(RemoteClamps, gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var body = LeashBodyScale(actor);
        var size = Math.Clamp(body * Math.Clamp(gear.Size, 0.3f, 3f), 0.1f, 4f);
        var up = Vector3.Transform(Vector3.UnitY, bodyTurn);
        var front = Vector3.Transform(Vector3.UnitZ, bodyTurn);
        var bodyLeft = Vector3.Transform(Vector3.UnitX, bodyTurn);
        PlaceStandIn(prop, skeleton, (left + right) * 0.5f, 2f);
        var ends = new Vector3[2];
        for(var s = 0; s < 2; s++) {
            var outWay = s == 0 ? leftOut : rightOut;
            var frame = ToyFrame(outWay, up, 0f);
            var turn = ToyFrame(outWay, up, s == 0 ? gear.Spin : -gear.Spin);
            var at = (s == 0 ? left : right) + (s == 0 ? bodyLeft : -bodyLeft) * (gear.Offset.X * body)
                     + Vector3.Transform(new Vector3(0f, gear.Offset.Y, gear.Offset.Z) * body, frame) + ToyBuzz(felt, size);
            if(!PutModelBone(pose, skeleton, s, at, turn, Vector3.Zero, size)) return;
            ends[s] = at + Vector3.Transform(ClampCordEnd * size, turn);
        }
        // (the cord hanging between the bullets)
        var span = Vector3.Distance(ends[0], ends[1]);
        var sag = 0.25f * span + 0.012f * size;
        var pts = new Vector3[ClampCordJoints];
        for(var k = 0; k < ClampCordJoints; k++) {
            var u = k / (float)(ClampCordJoints - 1);
            var bow = 4f * u * (1f - u);
            pts[k] = Vector3.Lerp(ends[0], ends[1], u) - up * (sag * bow) + front * (0.006f * size * bow);
        }
        for(var k = 0; k < ClampCordJoints; k++) {
            var tangent = SafeNormal(pts[Math.Min(k + 1, ClampCordJoints - 1)] - pts[Math.Max(k - 1, 0)], -bodyLeft);
            if(!PutModelBone(pose, skeleton, 2 + k, pts[k], ToyFrame(tangent, front, 0f), new Vector3(ClampCordX, 0f, ClampCordStep * k), size)) return;
        }
        HideToyBones(pose, skeleton, 2 + ClampCordJoints, pts[ClampCordJoints / 2], Quaternion.Identity);
    }

    // ---- the buzz heard: one-second pieces of a vibrator's hum, one after another while it's on - louder the stronger

    private readonly Dictionary<(nint, int), double> vibeSoundNext = new();
    private const int VibePieces = 12;
    private const double VibePieceGap = 1.0;   // (each piece 1.06 s: the next one starts as it fades)

    private void VibeSound((nint, int) key, Vector3 at, float strength, nint source) {
        var now = clock.Elapsed.TotalSeconds;
        if(vibeSoundNext.TryGetValue(key, out var next) && now < next) return;
        if(vibeSoundNext.Count > 64) vibeSoundNext.Clear();
        vibeSoundNext[key] = (now - next < 0.1 ? next : now) + VibePieceGap;
        PlaySound($"vibe_{toyRandom.Next(1, VibePieces + 1)}", at, 0.2f + 0.7f * Math.Clamp(strength, 0f, 1f), source: source);
    }

    private readonly Dictionary<nint, (SkinCloud Cloud, Vector3 Tip)> toyNippleRest = new();

    /// <summary>A clamp's place (world: 0 left, 1 right): the breast's tip on its skin - its most forward point at rest (the
    /// nipple), where it is now. (The breast bones' tip sits inside the breast.) No skin read yet: the bones'.</summary>
    private bool ToyNipple(nint actor, int side, out Vector3 point, out Vector3 outWay, bool front) {
        if(MeasuredNipple(actor, side, 0.002f, out point, out outWay, front)) return true;   // (measured: there)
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
        return NipplePoint(actor, side, out point, out outWay, front);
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

    private readonly Dictionary<nint, double> toyTrembleAt = new();   // (the bone update's: who last trembled with a toy, when)

    private void ToyReact(ToyRun run, double now) {
        var actor = run.Receiver;
        if(!toyShakes.TryGetValue(actor, out var k)) toyShakes[actor] = k = new ToyShake();
        var most = run.Most;
        var surge = most - k.MostWas > 0.3f;
        k.MostWas = most;
        if(most < 0.03f) return;
        // (the setting felt by eye, not straight: a curve - a little at the low end really is a little; 100% as it was meant,
        // past it on up straight)
        var shake = run.Shake <= 1f ? run.Shake * run.Shake : run.Shake;
        var jiggle = JiggleRunOf(actor, now);
        jiggle.Taken = true;
        if(shake > 0.001f) toyTrembleAt[actor] = now;   // (a soft shaft and the balls: not swung by it - PenisSoft.cs HipsAccel)
        var rootTurn = Root(actor, out _, out var turnNow, out _) ? turnNow : Quaternion.Identity;
        Vector3 Flat() { var a = toyRandom.NextSingle() * MathF.Tau; return new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)); }
        // the flesh: quick little shoves, all ways - a quiver
        if(now >= k.NextQuiver && shake > 0.001f) {
            k.NextQuiver = now + 0.05 + 0.05 * (1 - most);
            var way = Vector3.Transform(Flat() + Vector3.UnitY * (toyRandom.NextSingle() - 0.5f), rootTurn);
            JiggleImpact(actor, true, SafeNormal(way, Vector3.UnitY), (0.02f + 0.12f * most) * MathF.Min(shake, 2f));
        }
        // the body: trembling - small leans this way and that on the reaction's springs (body space)
        if(now >= k.NextTremble && shake > 0.001f) {
            k.NextTremble = now + 0.07 + toyRandom.NextDouble() * 0.06;
            var setting = shake;   // (its own setting - My toys' "My body trembles" - not the slaps' reaction strength)
            if(setting > 0.001f) {
                var angle = (0.15f + 0.55f * most) * setting * MathF.PI / 180f;
                var stiff = MathF.Sqrt(ReactStiff);
                var stiffHead = MathF.Sqrt(ReactStiff * 0.55f);
                jiggle.Hips.Kick(Flat() * angle * 0.35f * stiff * 1.9f, Vector3.Zero);
                jiggle.Upper.Kick(Flat() * angle * 0.5f * stiff * 1.9f, Flat() * angle * 0.4f * stiffHead * 1.7f);
            }
        }
        // a sudden one (the button, a pattern's jump): a flinch - a moan, a wince
        if(surge) {
            if(shake > 0.001f) ReactImpact(actor, jiggle, true, Vector3.Transform(Flat(), rootTurn), (0.3f + 0.3f * most) * MathF.Min(shake, 1.5f));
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
