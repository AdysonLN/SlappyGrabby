using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using static GrabbySlappy.GrabMath;

namespace GrabbySlappy;

/// <summary>Applies slap impulses, flesh and head jiggles, impact rings, toy triggers, and sounds for local and remote slaps.</summary>
internal sealed class SlapImpacts(Settings config, Holds holds, Jiggles jiggles, System.Collections.Concurrent.ConcurrentQueue<Action> slapsFelt,
    OwnToys ownToys, SoundClips clips, Sounds soundPlayer, Springs springs, HandGrips handGrips, SlapImpacts.CountStat Count) {
    /// <summary>Callback that increments a tracked plugin statistics counter.</summary>
    internal delegate void CountStat(ref int stat);

    private readonly List<(Vector2 At, float Pixels, double Time)> slapRings = new();

    internal void DrawRings(ImDrawListPtr draw, double now) {
        for(var i = slapRings.Count - 1; i >= 0; i--) {
            var (at, pixels, time) = slapRings[i];
            var age = (float)(now - time) / 0.3f;
            if(age >= 1) { slapRings.RemoveAt(i); continue; }
            draw.AddCircle(at, pixels * (1 + age), ImGui.GetColorU32(new Vector4(1f, 0.85f, 0.4f, 1 - age)), 32, 3f);
        }
    }

    /// <summary>A slap cut short - that hand's wanted for something else: it lands now, never silently gone.</summary>
    internal static void SlapLandsNow(HandHold? hold) {
        if(hold is not { Slap: true, Strike.SlapHit: false }) return;
        hold.LetGo(HandRelease.SlapLanded);
        try { hold.Strike.SlapImpact?.Invoke(); } catch(Exception ex) { Log.Warning($"[hands] the slap's hit failed ({ex})"); }
        hold.Strike.SlapImpact = null;
    }

    /// <summary>What's been slapped takes it, where a plain hand on the skin pulls nothing: a thigh twists round itself, the way the
    /// hand pushed it; a head's knocked; a hip passes some of it on to the thigh and the cheek on that side. <paramref name="outward"/>:
    /// the skin's facing there (world).</summary>
    private void SlapFlesh(nint actor, ZoneKind kind, SkinCloud? cloud, int vertex, Vector3 spot, Vector3 from, Vector3 outward, float boost = HandSlapBoost) {
        if(!config.Enabled) return;
        var v = cloud != null && vertex >= 0 && vertex < cloud.Vertices.Count ? cloud.Vertices[vertex] : null;
        if(kind is ZoneKind.Hair or ZoneKind.Ears || kind == ZoneKind.Skin && v != null && SlapOnHead(cloud!, v)) {
            if(!Root(actor, out var stands, out var facing, out var size) || !ModelPoint(actor, HandBody(actor), "j_kubi", out var neck)) return;
            var undo = Quaternion.Inverse(facing);
            // (the way the skin's pushed in, and a little the way the hand came)
            var push = SafeNormal(-SafeNormal(outward, Vector3.UnitZ) * .7f + SafeNormal(spot - from, -outward) * .3f, -outward);
            Vector3 arm = Vector3.Transform(spot - stands, undo) / size - neck, into = Vector3.Transform(push, undo);
            slapsFelt.Enqueue(() => jiggles.HeadSlap(actor, arm, into));
            return;
        }
        if(kind != ZoneKind.Skin || v == null || DrawnLalafell(actor)) return;
        // (a thigh under something more that's worn: that's skin as any, by its bone it's still the thigh)
        var thigh = v.Kind == ZoneKind.Thighs || v.PartBone.StartsWith("j_asi_a_", StringComparison.Ordinal);
        var onHip = !thigh && v.Area == TouchArea.Hips;
        var side = onHip ? v.Rest.X > 0 ? 0 : 1 : !thigh ? -1 : v.PartBone.EndsWith("_l", StringComparison.Ordinal) ? 0 : v.PartBone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
        if(side < 0) return;
        if(onHip) HipToCheek(actor, side, SafeNormal(spot - from, -outward), boost);
        var way = side == 0 ? -1f : 1f;                    // (hit square on: outward, as a thrust has it)
        var body = HandBody(actor);
        var s = SideName[side];
        if(ModelPoint(actor, body, $"j_asi_a_{s}", out var hip) && ModelPoint(actor, body, $"j_asi_b_{s}", out var knee) && Root(actor, out var at, out var turn, out var scale))
            way = SlapTwist(at + Vector3.Transform(hip * scale, turn), at + Vector3.Transform(knee * scale, turn), spot, from, way);
        var round = way;
        slapsFelt.Enqueue(() => jiggles.JiggleSlap(actor, side, round, onHip ? HipToThighShare : 1));
    }
    private const float HipToThighShare = .5f, HipToCheekShare = .4f;   // (of a slap right on them)
    private const float HipMost = 2.8f;   // (a cheek slapped harder than this goes no further, it's at its stop: from the hip it stays under half of that)

    /// <summary>A slap on the hip, as the cheek beside it feels it: its own slap, only weaker - the other one not at all.</summary>
    private void HipToCheek(nint actor, int side, Vector3 push, float boost) {
        if(!config.ZoneOn(ZoneKind.Butt) || LalaGuard(actor) || !Root(actor, out _, out var turn, out _)) return;
        var zone = Array.FindIndex(ZoneDef.All, z => z.Kind == ZoneKind.Butt && z.Bone.EndsWith(side == 0 ? "_l" : "_r", StringComparison.Ordinal));
        if(zone < 0) return;
        // (not to be found on the screen just now: about as it'd be)
        var there = handGrips.TargetFor(actor, zone, out var cheek);
        var back = there ? cheek.Outward : -Vector3.UnitZ;
        GrabRules.Slap(springs.Of(BodyFor(actor), zone), Vector3.Transform(push, Quaternion.Inverse(turn)), back, there ? cheek.SpinAxis : back, there ? cheek.Size : 1, MathF.Min(Strength(config) * boost, HipMost) * HipToCheekShare, random);
    }

    /// <summary>Skin (or hair) that goes with the head.</summary>
    internal static bool SlapOnHead(SkinCloud cloud, SkinVertex v) {
        if(v.Area == TouchArea.Hair) return true;
        var main = 0;
        for(var k = 1; k < v.Weights.Length && k < v.Bones.Length; k++) if(v.Weights[k] > v.Weights[main]) main = k;
        if(v.Bones.Length == 0 || v.Bones[main] < 0 || v.Bones[main] >= cloud.BoneNames.Count) return false;
        var name = cloud.BoneNames[v.Bones[main]];
        foreach(var start in new[] { "j_kao", "j_f_", "j_kami", "j_ex_h", "j_mimi", "j_zer" }) if(name.StartsWith(start, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Which way round a thigh goes, slapped there from there.</summary>
    internal static float SlapTwist(Vector3 hip, Vector3 knee, Vector3 spot, Vector3 from, float square) {
        var axis = SafeNormal(knee - hip, -Vector3.UnitY);
        var off = spot - hip;
        off = SafeNormal(off - axis * Vector3.Dot(off, axis), Vector3.UnitZ);
        var push = Vector3.Dot(Vector3.Cross(off, SafeNormal(spot - from, -off)), axis);
        return MathF.Abs(push) < .12f ? square : MathF.Sign(push);
    }

    /// <summary>A pair's hand slap landing here: the part jolts (from their side), its sound - a group slap's two hands:
    /// each its own part, one sound. Their slap sounds: a few a second at most, however many come.</summary>
    internal void RemoteSlapHit(RemotePlayer remote, HandHold hold) {
        if(!ObjectAlive(hold.Actor)) return;
        if(Objects.LocalPlayer is { } slapped && slapped.Address == hold.Actor) Count(ref config.StatSlapsTaken);
        ownToys.ToyHitNote(ToyHit.Slap, hold.Strike.Slapper, hold.Actor, config.Strength * HandSlapBoost);   // (your toy: if it's you slapped)
        // (anywhere on the skin, or a part that isn't to be found just now: no part to jolt - but it's heard, where the hand is)
        if(!handGrips.TargetFor(hold.Actor, hold.Zone, out var t)) {
            var there = hold.Arm.IntendedPalm != Vector3.Zero ? hold.Arm.IntendedPalm : hold.Part.SurfaceWorld;
            SlapFlesh(hold.Actor, ZoneDef.All[hold.Zone].Kind, hold.Spot.ClickedCloud, hold.Spot.ClickedVertex, there, SlapCameFrom(hold, there), hold.Part.OutwardWorld);
            RemoteSlapHeard(remote, hold, there);
            return;
        }
        var spring = springs.Of(BodyFor(hold.Actor), hold.Zone);
        var into = t.SlapWay != Vector3.Zero ? t.SlapWay
            : ToModel(SafeNormal(t.Centre - SlapCameFrom(hold, t.Centre), -Vector3.Transform(t.Outward, t.RootRotation)), t);
        if(spring.Zone.Chains != null) spring.BendFrom(t.Outward, t.BodyUp);
        GrabRules.Slap(spring, into, t.Outward, t.SpinAxis, t.Size, Strength(config) * HandSlapBoost, random);
        var partner = PartnerZone(t.Zone);
        if(!hold.Strike.SlapGroup && partner >= 0 && config.ZoneOn(ZoneDef.All[partner].Kind))
            GrabRules.Slap(springs.Of(BodyFor(t.Actor), partner), t.SlapWay != Vector3.Zero ? -t.Outward : into, t.Outward, t.SpinAxis, t.Size, Strength(config) * 0.35f * HandSlapBoost, random);
        SlapFlesh(t.Actor, ZoneDef.All[t.Zone].Kind, null, -1, t.Centre, SlapCameFrom(hold, t.Centre), hold.Part.OutwardWorld);
        RemoteSlapHeard(remote, hold, t.Centre);
    }

    /// <summary>The slapper's shoulders, about - gone meanwhile: from right in front of it.</summary>
    private Vector3 SlapCameFrom(HandHold hold, Vector3 spot) =>
        hold.Strike.Slapper != 0 && ObjectAlive(hold.Strike.Slapper) ? ActorAt(hold.Strike.Slapper) + Vector3.UnitY * 1.2f : spot + SafeNormal(hold.Part.OutwardWorld, Vector3.UnitZ);

    private void RemoteSlapHeard(RemotePlayer remote, HandHold hold, Vector3 at) {
        if(hold.Strike.SlapGroup && hold.Side == 1) return;   // (a group slap: the left hand's sound is the one)
        var now = DateTime.UtcNow;
        if((now - remote.Grabs.SlapSoundsFrom).TotalSeconds > 1) { remote.Grabs.SlapSoundsFrom = now; remote.Grabs.SlapSounds = 0; }
        if(++remote.Grabs.SlapSounds > 5) return;
        SlapSound(at, remote.Owner);
    }

    internal const float HandSlapBoost = 1.4f;   // (a slap by hand: this much harder)

    /// <summary>A group slap hits both parts at full strength, with one count and one sound.</summary>
    internal void SlapHit(Target t, Target? pair, int vertex, double now, float boost = 1f) {
        Count(ref config.StatSlapsGiven);
        ownToys.ToyHitNote(ToyHit.Slap, holds.ActingNow.Self?.Address ?? 0, t.Actor, config.Strength * boost);
        if(pair is { } both) {
            Full(t);
            Full(both);
        } else SlapOne(t, now, boost, vertex);
        SlapSound(t.Centre);

        void Full(Target one) {
            GrabRules.Slap(springs.Of(BodyFor(one.Actor), one.Zone), SlapInto(one), one.Outward, one.SpinAxis, one.Size, Strength(config) * boost, random);
            if(config.ShowCircles && one.Pixels > 0f) slapRings.Add((one.Screen, one.Pixels, now));
        }
    }

    /// <summary>A slap: into the body from the camera's side (the cheek next to it feels it too, a bit).</summary>
    private void SlapOne(Target t, double now, float boost, int vertex) {
        var spring = springs.Of(BodyFor(t.Actor), t.Zone);
        var into = SlapInto(t);
        if(spring.Zone.Chains != null) spring.BendFrom(t.Outward, t.BodyUp);   // its limits for the swing
        GrabRules.Slap(spring, into, t.Outward, t.SpinAxis, t.Size, Strength(config) * boost, random);
        var partner = PartnerZone(t.Zone);
        if(partner >= 0 && config.ZoneOn(ZoneDef.All[partner].Kind))
            GrabRules.Slap(springs.Of(BodyFor(t.Actor), partner), t.SlapWay != Vector3.Zero ? -t.Outward : into, t.Outward, t.SpinAxis, t.Size, Strength(config) * 0.35f * boost, random);
        if(config.ShowCircles && t.Pixels > 0f) slapRings.Add((t.Screen, t.Pixels, now));
        SlapFlesh(t.Actor, ZoneDef.All[t.Zone].Kind, Skin(t.Actor), vertex, t.Centre, holds.ActingNow.Self is { } slapper ? slapper.Position + Vector3.UnitY * 1.2f : t.Centre + Vector3.Transform(t.Outward, t.RootRotation), Vector3.Transform(t.Outward, t.RootRotation), boost);
    }

    /// <summary>A slap's sound, there: one of the takes at random (none there yet: nothing).</summary>
    private void SlapSound(Vector3 at, nint source = 0) {
        if(clips.SlapTakes() is var takes and > 0) soundPlayer.Play($"slap_{random.Next(1, takes + 1)}", at, 0.9f, source: source);
    }

    /// <summary>Which way a slap pushes (model space): the part's own way (a butt cheek: from outside in),
    /// or else away from the camera.</summary>
    internal static Vector3 SlapInto(Target t) {
        if(t.SlapWay != Vector3.Zero) return t.SlapWay;
        var into = CameraPosition(out var camera) ? SafeNormal(t.Centre - camera, -t.Outward) : -t.Outward;
        return ToModel(into, t);
    }
}
