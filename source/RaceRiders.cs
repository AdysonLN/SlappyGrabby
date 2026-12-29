using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using SlappyProps;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// As small as a kart takes. Last of all in a frame, right before it's drawn, whoever's in one is put into its seat: where their model is, how big, how they sit, their head grown. Before anything looks at them
// again - the drawing over, the next frame begun - all of that's back as it was. The game never hears of it: for it, and for everybody without this, they stand where they stood.
/// <summary>Whoever sits in a kart: as small as it takes them, and sat as one drives.</summary>
internal sealed class RaceRiders(GameParts parts, GameHub games) : Game(parts, games) {
    internal sealed class RaceAct { public float In, Cheer, Dizzy; public int Step = -1; public int Kart = -1; public string Key = string.Empty; public bool There; }
    internal Dictionary<nint, RaceAct> raceActs { get; } = ByAddress.Map<RaceAct>(); private readonly List<nint> raceGoneActs = new();
    internal struct RaceWas { public nint Object, Skeleton; public Vector3 At, BonesAt, Size, BonesSize; public Quaternion Turn, BonesTurn; public Vector3 PutAt, PutSize; public Quaternion PutTurn; public bool Round; public Vector4 Sight, PutSight; }
    private readonly List<(nint Who, RaceWas Was)> raceSmall = new(); private readonly List<(nint Who, int Partial, nint Pose, int Bone, hkQsTransformf Base, hkQsTransformf Put)> raceBones = new();
    private RaceBone[] raceNow1 = new RaceBone[512], raceNew1 = new RaceBone[512]; private readonly List<nint> raceHung = new();
    internal static readonly Quaternion RaceSeated = new(.5f, .5f, .5f, .5f);   // (their own left, up, ahead to a kart's)

    /// <summary>Out of it again, only whoever runs the race hasn't heard of it yet: not kept small in a kart till they have. You, as soon as you leave; a pair, as they say.</summary>
    private bool RaceLeft(Races.RaceLive live, nint who) {
        if(SelfActor()?.Address == who) return Games.Races.raceMine != live.Key; if(props.Find(live.Item, out var item) && (nint)item.P.Owner == who) return false;   // (whoever put it up says it with the race itself)
        foreach(var r in pairs.All) if(r.Owner == who) return r.Games.RaceWish?.Key != live.Key; return false;
    }
    /// <summary>(The bone update, every frame) who's in a kart, who's getting in or out.</summary>
    internal void RaceActsStep(float dt) {
        foreach(var a in raceActs.Values) a.There = false;
        foreach(var live in Games.Races.raceLives.Values) if(live.Seen == renderFrame && live.Off < Races.RaceFar) for(var i = 0; i < RaceTold.Karts; i++) if(live.Who[i] is var who && who != 0 && live.World.Karts[i].In && !Client.IsGPosing && !RaceLeft(live, who) && Games.Races.Podium.RaceStep_(live, i) is var step && (step >= 0 || !Games.Races.Podium.RacePodiumOn(live))) { if(!raceActs.TryGetValue(who, out var a)) { raceActs[who] = a = new RaceAct(); if(Root(who, out var stood, out _, out _)) PlaySound("rp_kart_small", stood + new Vector3(0, .9f, 0), .6f, far: 9, source: who); } if(a.There) continue; (a.There, a.Key, a.Kart, a.Step, a.Dizzy) = (true, live.Key, i, step, step >= 0 ? 0 : live.World.Karts[i].Dizzy); if(step >= 0) a.In = 1; a.Cheer += ((live.World.Told.Phase is RacePhase.Races or RacePhase.Over && live.World.Karts[i].Done && live.World.Place(i) <= 3 ? 1 : 0) - a.Cheer) * (1 - MathF.Exp(-dt * 7)); }
        raceGoneActs.Clear(); foreach(var (who, a) in raceActs) { a.In = Math.Clamp(a.In + (a.There ? dt / .95f : -dt / .75f), 0, 1); if(a.In <= 0 && !a.There) raceGoneActs.Add(who); } foreach(var who in raceGoneActs) raceActs.Remove(who);
    }
    /// <summary>(What somebody in a kart holds isn't seen: not put anywhere this frame.)</summary>
    internal void RaceHidesHeld() { if(raceActs.Count == 0) return; foreach(var item in props.All) if(!item.P.Placed && raceActs.TryGetValue((nint)item.P.Owner, out var a) && a.In > .25f) LooseModels.LooseHides(its.Models.ModelOf((nint)item.P.Owner, item.Slot)); }

    /// <summary>(The bone update, last of all.)</summary>
    internal unsafe void RaceShrinks() {
        if(raceActs.Count == 0 || !config.Enabled || Client.IsGPosing) return;
        foreach(var (who, act) in raceActs) {
            if(!ObjectAlive(who) || !Games.Races.raceLives.TryGetValue(act.Key, out var live) || !props.Find(live.Item, out var item) || act.Kart < 0) continue; var pose = Pose(who, out var skeleton); if(pose == null || skeleton == null) continue;
            var seat = RaceSeatOf(pose); if(!seat.Good) continue; var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject; if(draw == null) continue; var k = live.World.Karts[act.Kart]; var p = item.P; var w = SmoothStep(act.In); var sits = SmoothStep(Math.Clamp(act.In * 1.6f, 0, 1));
            var stands = act.Step >= 0; RacePoses(who, skeleton, pose, seat, k.Steer, act.Cheer, stands ? 0 : sits, 1 + (MathF.Max(1, config.RpRaceHead) - 1) * seat.Grows * sits, stands ? act.Step == 0 ? 1 : SmoothStep(.5f + .5f * MathF.Sin((float)(Games.Races.RaceNow % 100) * 2.6f + act.Step * 2.2f)) : 0, RacePodium.RaceDizzy(act.Dizzy, Games.Races.RaceNow));
            // where to: from where they stand, up and over, into the seat; smaller by as much every moment
            ref var o = ref draw->Object; ref var bones = ref skeleton->Transform; var was = new RaceWas { Object = (nint)draw, Skeleton = (nint)skeleton, At = o.Position, Size = o.Scale, Turn = o.Rotation, BonesAt = bones.Position, BonesSize = bones.Scale, BonesTurn = bones.Rotation }; if(!float.IsFinite(was.At.LengthSquared() + was.Size.LengthSquared())) continue;
            var small = seat.Scale * p.Size / RaceTrack.Big * k.Size; var to = Races.RaceAt(p, live.At[act.Kart]); var turn = Quaternion.Normalize(p.Grip.Turn * live.Turn[act.Kart] * RaceSeated); if(stands) { var (step, faces) = RacePodium.RaceStands(live.World.Track, act.Step, Games.Races.RaceNow); (to, turn, small) = (Races.RaceAt(p, step), Quaternion.Normalize(p.Grip.Turn * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, faces) * RaceSeated), seat.Scale * p.Size / RaceTrack.Big * 1.12f * RaceTrack.Grown); } var from = MathF.Max(was.Size.Y, .05f); var size = from * MathF.Pow(small / from, w); var at = Vector3.Lerp(was.At, to, w) + new Vector3(0, MathF.Sin(MathF.PI * w) * .55f * p.Size, 0); var spun = Quaternion.Normalize(Quaternion.Slerp(was.Turn, turn, w)); if(!float.IsFinite(at.LengthSquared() + size)) continue;
            var sq = stands ? 0 : live.Squash[act.Kart] * w; (was.PutAt, was.PutSize, was.PutTurn) = (at, new(size * (1 - .35f * sq), size * (1 + .8f * sq), size * (1 - .35f * sq)), spun);
            // (looked for down there, not at their own feet: Sights.cs. Yours reaches past the camera, so it's never out of the picture and never behind anything)
            var reach = 1.2f; if(SelfActor()?.Address == who && CameraPosition(out var eye)) reach = Math.Clamp(Vector3.Distance(eye, at) + .6f, reach, 12); was.PutSight = new(at, reach); was.Round = Sights.SightRound((nint)draw, at, reach, out was.Sight);
            (o.Position, o.Scale, o.Rotation) = (at, was.PutSize, spun); (bones.Position, bones.Scale, bones.Rotation) = (at, was.PutSize, spun); raceSmall.Add((who, was)); RaceWatches(who, draw, was, at);
            // (what's hung on them, a sword or a pair of wings, would stay as big as it is: out of sight)
            if(act.In > .25f) lock(Games.Pool.Hide.poolLow) { WeaponFollow.WeaponsOf(who, raceHung); foreach(var model in raceHung) if(!Games.Pool.Hide.poolLow.ContainsKey(model) && PoolHide.PoolLowered((CharacterBase*)model) is { } low) { Games.Pool.Hide.poolLow[model] = low; Games.Pool.Hide.poolLowered.Add((who, model)); } }
        }
    }
    /// <summary>(Before anything looks at them) as they were. What's been put somewhere else since, or somebody who's gone: left alone.</summary>
    internal unsafe void RaceGrows() {
        if(raceSmall.Count == 0 && raceBones.Count == 0) return; nint had = 0; var there = false; FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton* skeleton = null;
        foreach(var (who, was) in raceSmall) {
            if(!ObjectAlive(who) || Pose(who, out var sk) == null || (nint)sk != was.Skeleton) continue; var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject; if((nint)draw != was.Object) continue; ref var o = ref draw->Object; ref var bones = ref sk->Transform;
            if((Vector3)o.Position == was.PutAt) o.Position = was.At; if((Vector3)o.Scale == was.PutSize) o.Scale = was.Size; if((Quaternion)o.Rotation == was.PutTurn) o.Rotation = was.Turn; if((Vector3)bones.Position == was.PutAt) bones.Position = was.BonesAt; if((Vector3)bones.Scale == was.PutSize) bones.Scale = was.BonesSize; if((Quaternion)bones.Rotation == was.PutTurn) bones.Rotation = was.BonesTurn; if(LoggingOn && SelfActor()?.Address == who) RaceDrawn(was.Round, was.PutSight); if(was.Round) Sights.SightBack((nint)draw, was.PutSight, was.Sight);
        }
        hkaPose* pose = null; var partial = -1;
        foreach(var b in raceBones) {
            if(b.Who != had) { (had, there, partial) = (b.Who, ObjectAlive(b.Who) && Pose(b.Who, out skeleton) != null, -1); }
            if(!there) continue; if(b.Partial != partial) { partial = b.Partial; pose = partial < skeleton->PartialSkeletonCount ? skeleton->PartialSkeletons[partial].GetHavokPose(0) : null; if((nint)pose != b.Pose || pose != null && (pose->Skeleton == null || pose->ModelInSync == 0)) pose = null; } if(pose == null) continue;
            if(b.Bone >= pose->ModelPose.Length) continue; var bone = pose->ModelPose.Data + b.Bone; if(Same(*bone, b.Put)) *bone = b.Base;
        }
        raceSmall.Clear(); raceBones.Clear();
    }

    private int raceFrames, raceUndrawn; private double raceDrawnAt;
    /// <summary>(Debug logging on) how often you weren't drawn, in a kart.</summary>
    private void RaceDrawn(bool round, System.Numerics.Vector4 sight) { raceFrames++; if(!round || CameraPosition(out var eye) && Vector3.Distance(eye, new(sight.X, sight.Y, sight.Z)) > sight.W) raceUndrawn++; if(Games.Races.RaceNow - raceDrawnAt is >= 0 and < 10) return; if(raceFrames > 60) Log.Warning($"[race] you in a kart: might have been left out of the picture in {raceUndrawn} of {raceFrames} frames"); (raceDrawnAt, raceFrames, raceUndrawn) = (Games.Races.RaceNow, 0, 0); }
    private double raceWatchedAt = -9; private string raceWatched = string.Empty;
    /// <summary>(Debug logging on) you, in a kart: what the game makes of you, whenever that's another.</summary>
    private unsafe void RaceWatches(nint who, DrawObject* draw, in RaceWas was, Vector3 at) {
        if(!LoggingOn || SelfActor()?.Address != who || Games.Races.RaceNow - raceWatchedAt is >= 0 and < .5) return; raceWatchedAt = Games.Races.RaceNow; var c = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who; var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance(); var camera = manager != null ? manager->GetActiveCamera() : null;
        var now = FormattableString.Invariant($"flags {draw->Flags:X2}, round {(was.Round ? 1 : 0)}, alpha {c->Alpha:0.00}, through {((CharacterBase*)draw)->GetTransparency():0.00}, hidden {(int)c->GameObject.RenderFlags:X}, zoom {(camera != null ? *(int*)&camera->ZoomMode : -1)}"); if(now == raceWatched) return; raceWatched = now; CameraPosition(out var eye); Log.Warning($"[race] you in a kart: {now}; the camera {Vector3.Distance(eye, at):0.00} m from there, {Vector3.Distance(eye, was.At):0.00} from your own feet");
    }

    private unsafe RaceSeat RaceSeatOf(hkaPose* pose) {
        var bones = pose->Skeleton->Bones; var rig = Skeletons.Of(pose); if(rig.RaceSeat is { } seat) return seat;
        var n = Math.Min(bones.Length, Math.Min(pose->Skeleton->ParentIndices.Length, pose->Skeleton->ReferencePose.Length)); var names = new string[n]; var parents = new int[n]; var rest = new RaceBone[n];
        for(var i = 0; i < n; i++) { names[i] = bones[i].Name.String ?? string.Empty; int up = pose->Skeleton->ParentIndices[i]; parents[i] = up < i ? up : -1; var r = pose->Skeleton->ReferencePose[i]; var own = new RaceBone(ToVector(r.Translation), Quaternion.Normalize(new Quaternion(r.Rotation.X, r.Rotation.Y, r.Rotation.Z, r.Rotation.W))); rest[i] = parents[i] < 0 ? own : new(rest[parents[i]].At + Vector3.Transform(own.At, rest[parents[i]].Turn), Quaternion.Normalize(rest[parents[i]].Turn * own.Turn)); }
        return rig.RaceSeat = new RaceSeat(names, parents, rest);
    }
    /// <summary>Every bone of them where the seat has it; what isn't a limb (ears, cloth) with what it hangs on, as it was moving anyway.</summary>
    private unsafe void RacePoses(nint who, FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton* skeleton, hkaPose* pose, RaceSeat seat, float steer, float cheer, float w, float grown, float arms, Quaternion dizzy) {
        var n = Math.Min(seat.Parents.Length, Math.Min(pose->ModelPose.Length, pose->Skeleton->Bones.Length)); if(n < 1) return; if(raceNow1.Length < n) { raceNow1 = new RaceBone[n + 64]; raceNew1 = new RaceBone[n + 64]; } var now = raceNow1; var to = raceNew1; const hkaPose.PropagateOrNot dont = hkaPose.PropagateOrNot.DontPropagate;
        if(BoneAt(pose, 0, dont) == null || pose->ModelInSync == 0) return; var all = pose->ModelPose.Data; for(var i = 0; i < n; i++) { var b = all + i; now[i] = new(ToVector(b->Translation), Quaternion.Normalize(new Quaternion(b->Rotation.X, b->Rotation.Y, b->Rotation.Z, b->Rotation.W))); }
        for(var i = 0; i < n; i++) { if(seat.Own[i]) { var s = seat.Of(i, steer, cheer); to[i] = w >= .999f ? s : new(Vector3.Lerp(now[i].At, s.At, w), RaceSeat.Mid(now[i].Turn, s.Turn, w)); } else if(seat.Parents[i] is >= 0 and var up) { var by = Quaternion.Normalize(to[up].Turn * Quaternion.Inverse(now[up].Turn)); to[i] = new(to[up].At + Vector3.Transform(now[i].At - now[up].At, by), Quaternion.Normalize(by * now[i].Turn)); } else to[i] = now[i]; }
        // (stood up there: both arms up, off their own chest however that's moving)
        if(arms > .01f && seat.Chest is >= 0 and var chest) { var up = seat.Of(chest, 0, 1); var by = Quaternion.Normalize(to[chest].Turn * Quaternion.Inverse(up.Turn)); for(var i = 0; i < n; i++) if(seat.Arm[i]) { var a = seat.Of(i, 0, 1); to[i] = new(Vector3.Lerp(to[i].At, to[chest].At + Vector3.Transform(a.At - up.At, by), arms), RaceSeat.Mid(to[i].Turn, Quaternion.Normalize(by * a.Turn), arms)); } }
        var head = seat.Head; var neck = to[head].At; var tree = PovHead.Tree(pose); var nods = !dizzy.IsIdentity; foreach(var i in tree) if(i < n) { to[i].At = neck + Vector3.Transform((to[i].At - neck) * grown, dizzy); if(nods) to[i].Turn = Quaternion.Normalize(dizzy * to[i].Turn); } var next = 0;
        for(var i = 0; i < n; i++) { while(next < tree.Length && tree[next] < i) next++; Put(0, pose, i, to[i], next < tree.Length && tree[next] == i ? grown : 1); }
        // the face, the hair: skeletons of their own, hung on the head
        for(var p = 1; p < skeleton->PartialSkeletonCount; p++) {
            ref var hung = ref skeleton->PartialSkeletons[p]; int on = hung.ConnectedParentBoneIndex; if(on < 0 || on >= n) continue; var its = hung.GetHavokPose(0); if(its == null || its->Skeleton == null || BoneAt(its, 0, dont) == null || its->ModelInSync == 0) continue; var ones = its->ModelPose.Data; var by = Quaternion.Normalize(to[on].Turn * Quaternion.Inverse(now[on].Turn)); var big = Array.BinarySearch(tree, on) >= 0 ? grown : 1; var many = Math.Min(its->Skeleton->Bones.Length, its->ModelPose.Length);
            for(var i = 0; i < many; i++) { var b = ones + i; var at = to[on].At + Vector3.Transform(ToVector(b->Translation) - now[on].At, by) * big; Put(p, its, i, new(at, Quaternion.Normalize(by * new Quaternion(b->Rotation.X, b->Rotation.Y, b->Rotation.Z, b->Rotation.W))), big); }
        }
        void Put(int partial, hkaPose* of, int i, RaceBone at, float size) { var b = of->ModelPose.Data + i; if(!float.IsFinite(at.At.LengthSquared() + at.Turn.LengthSquared())) return; var had = *b; (b->Translation.X, b->Translation.Y, b->Translation.Z) = (at.At.X, at.At.Y, at.At.Z); (b->Rotation.X, b->Rotation.Y, b->Rotation.Z, b->Rotation.W) = (at.Turn.X, at.Turn.Y, at.Turn.Z, at.Turn.W); if(size != 1) { b->Scale.X *= size; b->Scale.Y *= size; b->Scale.Z *= size; } raceBones.Add((who, partial, (nint)of, i, had, *b)); }
    }
}
