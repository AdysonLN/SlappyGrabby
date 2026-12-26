using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// The toy remote's bone-update side (RemoteToy.cs): each buzzing one's toys on their body - Slappy's own models on
// stand-ins of their own (a G-spot vibrator, a plug, a shaft ring, nipple clamps - ToyModels/build_toys.py), shaking with how strong they are; an own item's own bones shaken instead; and the body
// with it: the flesh quivering, the body trembling (the DPS reactions' springs - React.cs, Jiggle.cs), moans and the
// face on the stronger moments.

/// <summary>Where a toy goes on somebody as they're posed now (all world), and what's there already.</summary>
internal sealed class ToyPlaces {
    internal delegate bool Way(nint who, int which, out Vector3 entry, out Vector3 way, out Vector3 mid, out Vector3 inside);
    internal delegate bool PlugWay(nint who, out Vector3 point, out Vector3 outWay, out Vector3 left, bool moved);
    internal delegate bool Line(nint who, out List<Vector3> line, out float radius);
    internal delegate bool RingWay(nint who, out Vector3 centre, out Vector3 way);
    internal delegate bool SpotWay(nint who, Vector3 rest, int side, out Vector3 point, out Vector3 outWay, float outBy);
    internal delegate bool TipWay(nint who, int side, out Vector3 point, out Vector3 outWay, bool front);

    /// <summary>A pussy (0) or butthole (1), and the way in: somebody's in it already; how far something is in it now.</summary>
    internal required Way Opening { get; init; }
    internal required Func<nint, int, bool> Taken { get; init; }
    internal required Action<nint, int, float, float, float> Filled { get; init; }
    internal required PlugWay Plug { get; init; }
    /// <summary>Which penis they have now; its line, base to tip; the ring on it by its bones, and how thick one is that isn't measured.</summary>
    internal required Func<nint, int> PenisMode { get; init; }
    internal required Line Shaft { get; init; }
    internal required RingWay ShaftRing { get; init; }
    internal required Func<float> UsualRadius { get; init; }
    /// <summary>A nipple (0 left, 1 right): by a spot on their skin at rest, or by its bones.</summary>
    internal required SpotWay NippleAt { get; init; }
    internal required TipWay Nipple { get; init; }
    internal required Func<nint, float> Size { get; init; }
}

/// <summary>What a toy is drawn by: a stand-in of its own, by its holder and slot.</summary>
internal sealed class ToyStands {
    internal required Func<nint, nint, nint> Of { get; init; }
    internal required Action<nint, nint, string> Want { get; init; }
    internal required Action<nint, nint, nint> Show { get; init; }
    /// <summary>They come without a character: as many at once as are asked for.</summary>
    internal required Func<bool> Loose { get; init; }
    /// <summary>Your phone's is still to come.</summary>
    internal required Func<bool> PhoneComing { get; init; }
}

/// <summary>How a body takes what it feels.</summary>
internal sealed class ToyFeelings {
    internal required Func<nint, double, JiggleRun> Body { get; init; }
    internal required Action<nint, bool, Vector3, float> Flesh { get; init; }
    internal required Action<nint, JiggleRun, bool, Vector3, float> Flinch { get; init; }
    internal required Action<nint, float> Moan { get; init; }
    internal required Action<nint, float, int> Face { get; init; }
}

/// <param name="play">A sound: its name, where, how loud, whose.</param>
internal sealed class ToysOnBodies(ToyPlaces places, ToyStands stands, ToyFeelings feelings, SkinNow skinNow, Action<string, Vector3, float, nint> play) {
    private readonly Retries<(nint Who, int Toy)> remoteToyRests = new();   // (one toy that failed: left out for a while, the others go on. RemoteToyCount: how they take them)
    private readonly Random toyRandom = new();      // (the bone update's own)

    private sealed class ToyShake { public double NextQuiver, NextTremble, NextMoan, NextFace; public float MostWas; }
    private readonly Dictionary<nint, ToyShake> toyShakes = ByAddress.Map<ToyShake>();
    private readonly WrittenOn<Written> ownToyWritten = new();
    private readonly HashSet<(nint Actor, nint Slot)> toyStandInsAsked = ByAddress.Set<(nint Actor, nint Slot)>(k => k.Actor);   // (asked for, not drawn yet)
    private double toyStandInAskedAt = -10;

    /// <summary>(The bone update, with the DPS) every buzzing one's toys and how they take them.</summary>
    /// <param name="others">Who has something else on them that's felt the same way, a wand (ToyBox.cs WandReactions): how they take it goes on.</param>
    internal void PoseToys(ToyRun[] runs, HashSet<nint> others, double now) {
        foreach(var run in runs) {
            if(!Presence.Has(run.Receiver) || DrawnLalafell(run.Receiver)) continue;
            for(var i = 0; i < RemoteToyCount; i++) {
                if(run.Gear[i] is not { On: true } gear || remoteToyRests.Rests((run.Receiver, i), now)) continue;
                try {
                    if(run.Felt[i] > 0.02f) VibeSound((run.Receiver, i), ActorAt(run.Receiver) + Vector3.UnitY * 0.9f, run.Felt[i], run.Receiver);
                    if(gear.Own) { ShakeOwnItem(run.Receiver, run.OwnBones[i], run.Felt[i]); continue; }
                    switch(i) {
                        // (a real DPS in that spot: it has it - the toy's out of the way, the opening the shaft's)
                        case RemoteVibe when !places.Taken(run.Receiver, Math.Clamp(gear.Spot, 0, 1)): PlaceVibrator(run.Receiver, gear, run.Felt[i]); break;
                        case RemotePlug when !places.Taken(run.Receiver, 1): PlacePlugToy(run.Receiver, gear, run.Felt[i]); break;
                        case RemoteRing: PlaceRingToy(run.Receiver, gear, run.Felt[i]); break;
                    }   // (the clamps: after the jiggle - PoseClamps)
                } catch(Exception ex) { RemoteToyFailed(run.Receiver, i, ex); }
            }
            React(run, now);
        }
        // (anyone no toy's on any more: their reactions' timers dropped)
        if(toyShakes.Count == 0) return;
        using var lent = Spare.List(out List<nint> over);
        foreach(var who in toyShakes.Keys) if(!On(runs, who) && !others.Contains(who)) over.Add(who);
        foreach(var who in over) toyShakes.Remove(who);
    }

    private static bool On(ToyRun[] runs, nint who) {
        foreach(var run in runs) if(run.Receiver == who) return true;
        return false;
    }

    /// <summary>(The bone update, after the jiggle) the nipple clamps - on the nipples where the jiggle's left them.</summary>
    internal void PoseClamps(ToyRun[] runs, double now) {
        foreach(var run in runs) {
            if(run.Gear[RemoteClamps] is not { On: true, Own: false } gear || remoteToyRests.Rests((run.Receiver, RemoteClamps), now) || !Presence.Has(run.Receiver) || DrawnLalafell(run.Receiver)) continue;
            try { PlaceClampsToy(run.Receiver, gear, run.Felt[RemoteClamps]); } catch(Exception ex) { RemoteToyFailed(run.Receiver, RemoteClamps, ex); }
        }
    }

    /// <summary>One's reaction - the toy remote's toys', a wand's (ToyBox.cs): one that fails is left out for a while, everyone's toys stay.</summary>
    internal void React(ToyRun run, double now) {
        if(remoteToyRests.Rests((run.Receiver, RemoteToyCount), now)) return;
        try { ToyReact(run, now); } catch(Exception ex) { RemoteToyFailed(run.Receiver, RemoteToyCount, ex); }
    }

    /// <summary>Their skin's been let go of: what was made from it goes too.</summary>
    internal void ForgetSkin(nint who) {
        toyNippleRest.Remove(who);
        ringSkins.Remove(who);
    }

    private void RemoteToyFailed(nint who, int toy, Exception ex) =>
        Log.Error(ex, $"[toy remote] {(toy < RemoteModelTypes.Length ? RemoteModelTypes[toy] : "a reaction")} on one failed, left out for {remoteToyRests.Failed((who, toy), clock.Elapsed.TotalSeconds):0} s");

    /// <summary>A buzz: a little way off where it sits, a different way each frame.</summary>
    private Vector3 ToyBuzz(float felt, float size) =>
        new Vector3(toyRandom.NextSingle() * 2 - 1, toyRandom.NextSingle() * 2 - 1, toyRandom.NextSingle() * 2 - 1) * (0.0016f * Math.Clamp(felt, 0f, 1f) * size);

    private readonly Dictionary<(int Kind, Vector3 Colour), string> looks = new();   // (asked for each frame)
    private string LookOf(int kind, Vector3 colour) {
        if(looks.TryGetValue((kind, colour), out var look)) return look;
        if(looks.Count >= 64) looks.Clear();   // (a colour being dragged)
        return looks[(kind, colour)] = RemoteLook(kind, colour);
    }

    /// <summary>The toy's stand-in on this one - null pose until it's made and drawn.</summary>
    private unsafe nint ToyStandIn(nint actor, int kind, string look, out hkaPose* pose, out Skeleton* skeleton) {
        pose = null;
        skeleton = null;
        var key = (actor, RemoteToySlots[kind]);
        var prop = stands.Of(actor, RemoteToySlots[kind]);
        if(prop == 0 && !stands.Loose() && !toyStandInsAsked.Contains(key)) {
            // (made one at a time, each once the one before is drawn: several made at once loaded each other's models - a
            // whole leash drawn for each toy, the phone drawn as a plug)
            var now = clock.Elapsed.TotalSeconds;
            toyStandInsAsked.RemoveWhere(k => stands.Of(k.Actor, k.Slot) != 0 || now - toyStandInAskedAt > 5);
            if(toyStandInsAsked.Count > 0 || stands.PhoneComing() || now - toyStandInAskedAt < 0.5) return 0;
            toyStandInsAsked.Add(key);
            toyStandInAskedAt = now;
        }
        stands.Want(actor, RemoteToySlots[kind], look);
        if(prop == 0) return 0;
        pose = MinionPose(prop, out skeleton);
        if(pose == null || skeleton == null) return 0;
        stands.Show(prop, actor, RemoteToySlots[kind]);
        return prop;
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
        if(!places.Opening(actor, which, out var entry, out var way, out var midAt, out var insideAt)) return;
        var prop = ToyStandIn(actor, RemoteVibe, LookOf(RemoteVibe, gear.Color), out var pose, out var skeleton);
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
        using var lentPoints = Spare.Array(J, out Vector3[] points);
        using var lentTurns = Spare.Array(J, out Quaternion[] turns);
        using var lentShrink = Spare.Array(J, out float[] shrink);
        for(var i = 0; i < J; i++) { points[i] = baseAt + Vector3.Transform(rest[i] * size, baseTurn); turns[i] = baseTurn; shrink[i] = 1; }
        var tipAt = baseAt + Vector3.Transform(RemoteVibeTip * size, baseTurn);
        // the bend: as the test toy's (DpsProp.cs) - along the way in, what's past the point pushed into itself
        using var lentAlong = Spare.Array(J, out float[] along);
        for(var i = 1; i < J; i++) along[i] = along[i - 1] + Vector3.Distance(points[i], points[i - 1]);
        var tip = Vector3.Distance(tipAt, points[J - 1]);
        var length = along[J - 1] + tip;
        var far = Vector3.Distance(entry, points[0]);
        if(length > 0.01f && far > 1e-4f && float.IsFinite(far)) {
            var weight = SmoothStep(Math.Clamp((2.2f * length - far) / (0.95f * length), 0f, 1f));
            places.Filled(actor, which, length - far, weight, 1f);
            using var lentLine = Spare.Array(4, out Vector3[] line);
            (line[0], line[1], line[2], line[3]) = (points[0], entry, midAt, insideAt);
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
            var index = LeashBoneN(pose, k);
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
        if(!places.Plug(actor, out var point, out var outWay, out var leftWay, moved: gear.Offset != Vector3.Zero)) return;
        var prop = ToyStandIn(actor, RemotePlug, LookOf(RemotePlug, gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var body = places.Size(actor);
        var size = Math.Clamp(body * Math.Clamp(gear.Size, 0.3f, 3f), 0.1f, 4f);
        var up = Vector3.Cross(outWay, leftWay);
        var frame = ToyFrame(-outWay, up, 0f);
        var turn = ToyFrame(-outWay, up, gear.Spin);
        var at = point + outWay * (RemotePlugFlange * size) + Vector3.Transform(gear.Offset * body, frame) + ToyBuzz(felt, size);
        PlaceStandIn(prop, skeleton, at, 2f);
        if(!PutModelBone(pose, skeleton, 0, at, turn, Vector3.Zero, size)) return;
        HideToyBones(pose, skeleton, 1, at, turn);
        places.Filled(actor, 1, 0.03f * size, 1f, 1.3f);   // (the butthole round it)
    }

    // ---- the shaft ring: round the shaft where its skin is now (its weights - not its bones), as thick as it is there;
    // its pod on top

    private const float RemoteRingInner = 0.0160f;   // (the model's inside)
    private const float RemoteRingAlong = 0.06f;     // (where it sits on the shaft: 0 base, 1 its last joint)

    private unsafe void PlaceRingToy(nint actor, RemoteToyGear gear, float felt) {
        // (a penis drawn only - the bones are there without one)
        if(PenisShown(actor) != true || !Root(actor, out _, out var bodyTurn, out var bodyScale)) return;
        var body = MathF.Max(bodyScale.Y, 0.3f);
        var length = places.Shaft(actor, out var line, out var lineRadius) ? LineLength(line) : 0f;
        var alongShaft = Math.Clamp(RemoteRingAlong + (length > 0.02f ? gear.Offset.Z * body / length : 0f), 0f, 0.92f);
        // (measured, and not moved by hand: round it as measured - MeasuredParts.cs)
        if(!(gear.Offset == Vector3.Zero && MeasuredShaftRing(actor, RemoteRingAlong, places.PenisMode(actor) == PenisFlaccid, out var centre, out var way, out var radius)) &&
           !ShaftSkinRing(actor, alongShaft, out centre, out way, out radius)) {
            if(length > 0.02f) { LineAt(line, alongShaft * length, out centre, out way); radius = lineRadius; }
            else if(places.ShaftRing(actor, out centre, out way)) radius = places.UsualRadius() * body;
            else return;
        }
        var prop = ToyStandIn(actor, RemoteRing, LookOf(RemoteRing, gear.Color), out var pose, out var skeleton);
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

    /// <summary>The skin points at a place along a shaft, and those a bit further on: from this skin, for this chain and place.</summary>
    private sealed record RingSkin(SkinCloud Cloud, int Chain, float At, int[] Here, int[] On);
    private readonly Dictionary<nint, RingSkin> ringSkins = ByAddress.Map<RingSkin>();

    /// <summary>The shaft's cross-section <paramref name="along"/> it (0 base, 1 its last joint) where its skin is drawn now
    /// - its middle, the way along it, how thick (world). False: no skin read, or none there.</summary>
    private unsafe bool ShaftSkinRing(nint actor, float along, out Vector3 centre, out Vector3 way, out float radius) {
        centre = way = default;
        radius = 0f;
        var mode = places.PenisMode(actor);
        if(mode == PenisNone) return false;
        RequestSkin(actor);
        if(Skin(actor) is not { } cloud) return false;
        var chain = mode == PenisFlaccid ? 1 : 0;
        if(!ringSkins.TryGetValue(actor, out var known) || known.Cloud != cloud || known.Chain != chain || MathF.Abs(known.At - along) > 0.002f) {
            ByAddress.MakeRoom(ringSkins, 16, actor);
            ringSkins[actor] = known = new RingSkin(cloud, chain, along, RingPoints(cloud, chain, along), RingPoints(cloud, chain, MathF.Min(along + 0.12f, 1f)));
        }
        if(known.Here.Length < 8 || known.On.Length < 8) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = BodyFor(actor);
        using var lentHere = Spare.List(out List<Vector3> here);
        bool Middle(int[] picked, out Vector3 middle, List<Vector3>? keep) {
            middle = Vector3.Zero;
            var n = 0;
            foreach(var i in picked) {
                if(i < 0 || i >= cloud.Vertices.Count || !skinNow.SkinPointNow(body, pose, cloud, cloud.Vertices[i], out var p, out _)) continue;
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
        using var lentRadii = Spare.List(out List<float> radii);
        foreach(var p in here) { var off = p - a; radii.Add((off - wayModel * Vector3.Dot(off, wayModel)).Length()); }
        radii.Sort();
        radius = radii[radii.Count / 2] * rootScale.Y;
        centre = rootAt + Vector3.Transform(a * rootScale, rootTurn);
        way = SafeNormal(Vector3.Transform(wayModel, rootTurn), Vector3.UnitZ);
        return float.IsFinite(centre.X) && radius > 0.002f;
    }

    /// <summary>The shaft's skin points round it at a place along it (up to 64, spread out).</summary>
    private static int[] RingPoints(SkinCloud cloud, int chain, float along) {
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
        var prop = ToyStandIn(actor, RemoteClamps, LookOf(RemoteClamps, gear.Color), out var pose, out var skeleton);
        if(prop == 0) return;
        var body = places.Size(actor);
        var size = Math.Clamp(body * Math.Clamp(gear.Size, 0.3f, 3f), 0.1f, 4f);
        var up = Vector3.Transform(Vector3.UnitY, bodyTurn);
        var front = Vector3.Transform(Vector3.UnitZ, bodyTurn);
        var bodyLeft = Vector3.Transform(Vector3.UnitX, bodyTurn);
        PlaceStandIn(prop, skeleton, (left + right) * 0.5f, 2f);
        using var lentEnds = Spare.Array(2, out Vector3[] ends);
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
        using var lentPts = Spare.Array(ClampCordJoints, out Vector3[] pts);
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

    private readonly Dictionary<(nint, int), double> vibeSoundNext = ByAddress.Map<(nint, int), double>(k => k.Item1);
    private const int VibePieces = 12;
    private const double VibePieceGap = 1.0;   // (each piece 1.06 s: the next one starts as it fades)

    internal void VibeSound((nint, int) key, Vector3 at, float strength, nint source) {
        var now = clock.Elapsed.TotalSeconds;
        if(vibeSoundNext.TryGetValue(key, out var next) && now < next) return;
        ByAddress.MakeRoom(vibeSoundNext, 64, key);
        vibeSoundNext[key] = (now - next < 0.1 ? next : now) + VibePieceGap;
        play($"vibe_{toyRandom.Next(1, VibePieces + 1)}", at, 0.2f + 0.7f * Math.Clamp(strength, 0f, 1f), source);
    }

    private readonly Dictionary<nint, (SkinCloud Cloud, Vector3 Tip)> toyNippleRest = ByAddress.Map<(SkinCloud Cloud, Vector3 Tip)>();

    /// <summary>A clamp's place (world: 0 left, 1 right): the breast's tip on its skin - its most forward point at rest (the
    /// nipple), where it is now. (The breast bones' tip sits inside the breast.) No skin read yet: the bones'.</summary>
    private bool ToyNipple(nint actor, int side, out Vector3 point, out Vector3 outWay, bool front) {
        if(MeasuredNipple(actor, side, 0.002f, out point, out outWay, front)) return true;   // (measured: there)
        RequestSkin(actor);
        if(Skin(actor) is { } cloud) {
            if(!toyNippleRest.TryGetValue(actor, out var known) || known.Cloud != cloud) {
                var best = float.MinValue;
                var rest = Vector3.Zero;
                foreach(var v in cloud.Vertices)
                    if(v.Kind == ZoneKind.Breasts && v.PartBone.EndsWith("_l", StringComparison.Ordinal) && v.Rest.Z > best) { best = v.Rest.Z; rest = v.Rest; }
                ByAddress.MakeRoom(toyNippleRest, 128, actor);
                toyNippleRest[actor] = known = (cloud, rest);
            }
            if(known.Tip != Vector3.Zero && places.NippleAt(actor, known.Tip, side, out point, out outWay, 0.002f)) return true;
        }
        return places.Nipple(actor, side, out point, out outWay, front);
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
                var start = ownToyWritten.TryGetValue(pose, i, out var last) && last.Valid && Near(*bone, last.Result) ? last.Base : *bone;
                var moved = start;
                var by = ToyBuzz(felt, size) * 1.2f;
                moved.Translation.X += by.X; moved.Translation.Y += by.Y; moved.Translation.Z += by.Z;
                *bone = moved;
                ownToyWritten[pose, i] = new Written { Valid = true, Base = start, Result = moved };
            }
        }
    }

    // ---- the body taking it

    private readonly Dictionary<nint, double> toyTrembleAt = ByAddress.Map<double>();   // (the bone update's: who last trembled with a toy, when)

    /// <summary>They're trembling with a toy, or were just now.</summary>
    internal bool Trembles(nint who, double now) => toyTrembleAt.TryGetValue(who, out var trembled) && now - trembled < 0.4;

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
        var jiggle = feelings.Body(actor, now);
        jiggle.Taken = true;
        if(shake > 0.001f) toyTrembleAt[actor] = now;   // (a soft shaft and the balls: not swung by it - PenisSoft.cs HipsAccel)
        var rootTurn = Root(actor, out _, out var turnNow, out _) ? turnNow : Quaternion.Identity;
        Vector3 Flat() { var a = toyRandom.NextSingle() * MathF.Tau; return new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)); }
        // the flesh: quick little shoves, all ways - a quiver
        if(now >= k.NextQuiver && shake > 0.001f) {
            k.NextQuiver = now + 0.05 + 0.05 * (1 - most);
            var way = Vector3.Transform(Flat() + Vector3.UnitY * (toyRandom.NextSingle() - 0.5f), rootTurn);
            feelings.Flesh(actor, true, SafeNormal(way, Vector3.UnitY), (0.02f + 0.12f * most) * MathF.Min(shake, 2f));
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
            if(shake > 0.001f) feelings.Flinch(actor, jiggle, true, Vector3.Transform(Flat(), rootTurn), (0.3f + 0.3f * most) * MathF.Min(shake, 1.5f));
            feelings.Moan(actor, 1.0f + most);   // (no partner: a remote)
            feelings.Face(actor, 0.3f + 0.6f * most, 3);
            k.NextMoan = now + 1.2;
        }
        // moans now and then while it's strong - the stronger, the more often; the face gone further with it
        if(now >= k.NextMoan && most > 0.35f) {
            k.NextMoan = now + 1.0 + toyRandom.NextDouble() * 1.6 - most * 0.5;
            feelings.Moan(actor, 0.4f + 1.1f * most);
        }
        if(now >= k.NextFace) {
            k.NextFace = now + 0.3;
            feelings.Face(actor, 0.2f + 0.65f * most, 0);
        }
    }
}
