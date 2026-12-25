using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The drip test (Test Toy settings): a click and it drips out of the spot picked - on your screen only. One stand-in of
// the plugin's own (LeashFiles/m8146b0001_drip.mdl, on the leash's skeleton) carries three sets of pieces, each its own
// bones: a drip on two (its head stays at the opening, its tail hangs and runs down), a drop on one, a puddle on one.
// Each set goes round: tucked away inside - out at the opening - hangs, longer and thinner - lets go of a drop - the drop
// falls to the floor (the game's own ground, as the chains find it) - a puddle there that spreads, then sinks away -
// and back inside, waiting. Nothing sticks to the skin yet: the test is the look - the pieces, the material, the motion.
public sealed partial class Plugin {
    internal const string DripType = "drip";
    private static readonly nint DripSlot = 7;
    private string DripLook => LookKey(DripType, "silver", config.CumColor);

    /// <summary>The drips' material made again (their glow changed) and put on.</summary>
    internal void RefreshDripLook() { RefreshLook(DripLook); RefreshLook(CumShotLook); RefreshLook(CumStrandLook); }
    private const float DripCapsuleLength = 0.02f;
    internal static float DripSeeThrough = 0.5f;     // (the game's fade on the drips' model: 1 solid - half way, either way round)   // (the model's: head ring at 0, tail ring there)

    internal enum DripStage { Idle, Out, Hang, Snap, Fall, Puddle, Sink }

    internal sealed class DripSet {
        public DripStage Stage;
        public double At;              // (when this stage began)
        public double Wait;            // (idle: when to go again)
        public float Length, Width = 1f, Most;
        public Vector3 Tail, TailSpeed;
        public Vector3 Drop, DropSpeed;
        public float Floor;
        public Vector3 Puddle;
        public float PuddleSize, PuddleSink;
        public float Size = 1f;
    }

    private readonly DripSet[] dripSets = { new(), new(), new() };
    internal int dripSpot;                 // (0 pussy, 1 anus)
    internal bool dripLoop;                // (keeps dripping, set after set)
    private double dripUntil;              // (the stand-in kept till then)
    private int dripStarts;                // (drips asked for, still to start)
    private double dripNextStart;
    private double dripLastAt;
    private readonly Random dripRandom = new();

    /// <summary>The button: a few drips out of the spot, one after another.</summary>
    internal void DripTestStart(int spot) {
        dripActor = 0;
        dripSpot = Math.Clamp(spot, 0, 1);
        dripStarts = 3;
        dripNextStart = clock.Elapsed.TotalSeconds;
        dripUntil = clock.Elapsed.TotalSeconds + 15;
    }

    internal void DripTestStop() {
        dripLoop = false;
        dripStarts = 0;
        foreach(var s in dripSets) s.Stage = DripStage.Idle;
        dripUntil = 0;
    }

    private nint dripActor;   // (whose hole: 0 yours - else a pair's, shown here as they drip)

    /// <summary>A pair's hole dripping: shown on theirs (yours going: not - yours first).</summary>
    private void DripStartFor(nint actor, int spot) {
        if(actor == 0 || DripTestBusy) return;
        dripActor = actor;
        dripSpot = Math.Clamp(spot, 0, 1);
        dripStarts = 3;
        dripNextStart = clock.Elapsed.TotalSeconds;
        dripUntil = clock.Elapsed.TotalSeconds + 15;
    }

    internal bool DripTestBusy => dripLoop || dripStarts > 0 || Array.Exists(dripSets, s => s.Stage != DripStage.Idle);

    /// <summary>(The bone update, after the DPS) the drips moved on a frame and put on the stand-in's bones.</summary>
    private unsafe void ApplyDripTest() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(dripLastAt > 0 ? now - dripLastAt : 0, 0, 0.05);
        dripLastAt = now;
        if(dripLoop) dripUntil = now + 10;
        if(now > dripUntil && !DripTestBusy) return;
        if(!config.Enabled || !CumOn || SelfActor() is not { } self) { DripTestStop(); return; }
        var who = dripActor != 0 ? dripActor : self.Address;
        if(dripActor != 0 ? !ObjectAlive(who) || DrawnLalafell(who) : SelfLalafell) { DripTestStop(); return; }
        WantLeashActor(who, DripSlot, dripActor != 0 ? LookKey(DripType, "silver", CumStyleOf(who).Color) : DripLook);   // (theirs: their colour)
        var actor = LeashActorOf(who, DripSlot);
        if(actor == 0) return;
        var pose = MinionPose(actor, out var skeleton);
        if(pose == null || skeleton == null) return;
        if(!Root(who, out var rootAt, out var bodyTurn, out var bodyScale)) return;
        var size = Math.Clamp(MathF.Max(bodyScale.Y, 0.3f), 0.3f, 3f);
        // the spot: where it opens, which way is out
        if((dripActor != 0 ? DpsHoleFor(who, dripSpot) : MyHole(dripSpot)) is not { Set: true } hole || !DpsHoleWorld(who, dripSpot, hole, out var opening, out var way)) return;
        var outward = SafeNormal(-way, -Vector3.UnitY);
        var mouth = opening + outward * 0.004f * size;
        var tucked = opening - outward * 0.01f * size;
        var gravity = new Vector3(0, -9.8f, 0);

        // (new drips: started one after another, a little apart - or, kept going, whenever a set's free and its wait's over)
        foreach(var s in dripSets) {
            if(s.Stage != DripStage.Idle) continue;
            var go = false;
            if(dripStarts > 0 && now >= dripNextStart) { go = true; dripStarts--; dripNextStart = now + 0.5 + dripRandom.NextDouble() * 0.6; }
            else if(dripLoop && dripStarts == 0 && now >= s.Wait) go = true;
            if(!go) continue;
            s.Stage = DripStage.Out;
            s.At = now;
            s.Size = (0.8f + (float)dripRandom.NextDouble() * 0.5f) * Math.Clamp(CumStyleOf(who).Thickness, 0.4f, 2.5f);
            s.Most = (0.035f + (float)dripRandom.NextDouble() * 0.035f) * size * s.Size;
            s.Length = 0;
            s.Width = 1f;
            s.Tail = mouth;
            s.TailSpeed = Vector3.Zero;
        }

        foreach(var s in dripSets) {
            var t = (float)(now - s.At);
            switch(s.Stage) {
                case DripStage.Out:
                    // (out of the opening: grows from nothing, the tail sliding out along the way out)
                    s.Length = DripCapsuleLength * size * Math.Min(t / 0.35f, 1f);
                    s.Tail = mouth + outward * s.Length;
                    if(t >= 0.35f) { s.Stage = DripStage.Hang; s.At = now; }
                    break;
                case DripStage.Hang: {
                    // (hanging from the opening: the tail a weight on a spring, pulled down - longer and thinner as it goes)
                    s.Length = MathF.Min(s.Length + dt * (0.012f + 0.02f * (float)dripRandom.NextDouble()) * size, s.Most);
                    s.Width = MathF.Max(0.45f, 1f - 0.5f * s.Length / MathF.Max(s.Most, 1e-4f));
                    var want = mouth + SafeNormal(Vector3.Normalize(gravity) * 0.85f + outward * 0.15f, -Vector3.UnitY) * s.Length;
                    var pull = (want - s.Tail) * 120f - s.TailSpeed * 10f;
                    s.TailSpeed += pull * dt;
                    s.Tail += s.TailSpeed * dt;
                    var arm = s.Tail - mouth;
                    if(arm.Length() > s.Length * 1.2f && arm.Length() > 1e-5f) s.Tail = mouth + arm / arm.Length() * s.Length * 1.2f;
                    if(s.Length >= s.Most - 1e-5f && t > 0.4f) {
                        // (it lets go: a drop from the tail, falling - the drip snaps back up)
                        s.Stage = DripStage.Snap; s.At = now;
                        s.Drop = s.Tail;
                        s.DropSpeed = s.TailSpeed * 0.5f;
                        s.Floor = CumFloor(s.Drop, who);
                    }
                    break;
                }
                case DripStage.Snap:
                    // (the drip back up into the opening and gone; the drop already falling)
                    s.Length = MathF.Max(0f, s.Length * (1f - dt * 10f));
                    s.Tail = mouth + SafeNormal(s.Tail - mouth, outward) * s.Length;
                    StepDrop(s, gravity, dt, now);
                    if(t > 0.3f && s.Stage == DripStage.Snap) s.Stage = DripStage.Fall;
                    break;
                case DripStage.Fall:
                    StepDrop(s, gravity, dt, now);
                    break;
                case DripStage.Puddle:
                    // (on the floor: spreads out, then lies there a moment)
                    s.PuddleSize = Math.Min(1f, 0.35f + t / 0.5f) * s.Size;
                    if(t > 0.35f) { s.Stage = DripStage.Sink; s.At = now; }   // (a splash: then it's part of the puddle)
                    break;
                case DripStage.Sink:
                    // (soaks away: down into the floor, smaller)
                    s.PuddleSink = Math.Min(t / 0.5f, 1f);
                    if(t >= 0.5f) {
                        s.Stage = DripStage.Idle;
                        s.Wait = now + 0.3 + dripRandom.NextDouble() * 1.5;
                    }
                    break;
            }
        }

        // onto the stand-in's bones: each set's head (4k), tail (4k+1), drop (4k+2), puddle (4k+3); the rest away inside
        if(((GameObjectStruct*)actor)->DrawObject is var shown && shown != null) {
            if(!shown->IsVisible) shown->IsVisible = true;
            // (see-through: the game's own fade for a model - as a character close to the camera fades - held half way)
            var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)shown;
            var fade = CumSolid;   // (the slider: 1 solid)
            if(MathF.Abs(model->GetTransparency() - fade) > 0.005f) model->SetTransparency(fade);
        }
        PlaceStandIn(actor, skeleton, rootAt, 2f);
        var root = skeleton->Transform;
        var standAt = (Vector3)root.Position;
        Quaternion standTurn = root.Rotation;
        var standScale = MathF.Max(root.Scale.Y, 0.01f);
        var toModel = Quaternion.Inverse(standTurn);
        void Put(int bone, Vector3 at, Quaternion turn, float grow) {
            var index = LeashBoneN(pose, bone);
            var b = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(b == null) return;
            var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
            grow = MathF.Max(grow, 0.0001f);
            var world = at + Vector3.Transform(boneRest * grow, turn);
            var tr = Vector3.Transform(world - standAt, toModel) / standScale;
            var q = Quaternion.Normalize(toModel * turn * boneRestTurn);
            if(!float.IsFinite(tr.X + tr.Y + tr.Z + q.W)) return;
            b->Translation.X = tr.X; b->Translation.Y = tr.Y; b->Translation.Z = tr.Z; b->Translation.W = 1;
            b->Rotation.X = q.X; b->Rotation.Y = q.Y; b->Rotation.Z = q.Z; b->Rotation.W = q.W;
            b->Scale.X = b->Scale.Y = b->Scale.Z = grow / standScale; b->Scale.W = 1;
        }
        for(var k = 0; k < 3; k++) {
            var s = dripSets[k];
            var drip = s.Stage is DripStage.Out or DripStage.Hang or DripStage.Snap && s.Length > 1e-4f;
            if(drip) {
                // (the capsule's z from head to tail: the head bone at the opening, the tail bone placed so its ring is on the tail)
                var along = s.Tail - mouth;
                var turn = FromTo(Vector3.UnitZ, SafeNormal(along, outward));
                var widthGrow = size * s.Size * s.Width;
                var stretch = along.Length();
                Put(4 * k, mouth, turn, widthGrow);
                Put(4 * k + 1, mouth + Vector3.Transform(Vector3.UnitZ, turn) * (stretch - DripCapsuleLength * widthGrow), turn, widthGrow);
            } else {
                Put(4 * k, tucked, Quaternion.Identity, 0f);
                Put(4 * k + 1, tucked, Quaternion.Identity, 0f);
            }
            var dropShown = s.Stage is DripStage.Snap or DripStage.Fall;
            if(dropShown) {
                // (a drop: stretched along the way it falls)
                var turn = FromTo(Vector3.UnitY, SafeNormal(-s.DropSpeed, Vector3.UnitY));
                Put(4 * k + 2, s.Drop, turn, size * s.Size);
            } else Put(4 * k + 2, tucked, Quaternion.Identity, 0f);
            if(s.Stage is DripStage.Puddle or DripStage.Sink) {
                var grow = 1.8f * size * s.PuddleSize * (1f - 0.6f * s.PuddleSink);
                var at = s.Puddle - Vector3.UnitY * (0.003f * size * s.PuddleSink);
                Put(4 * k + 3, at, bodyTurn, grow);
            } else Put(4 * k + 3, tucked, Quaternion.Identity, 0f);
        }
        for(var b = 12; b <= 15; b++) Put(b, tucked, Quaternion.Identity, 0f);
    }

    /// <summary>A falling drop a frame on: gravity - and the floor under it reached, a puddle there.</summary>
    private void StepDrop(DripSet s, Vector3 gravity, float dt, double now) {
        s.DropSpeed += gravity * dt;
        s.Drop += s.DropSpeed * dt;
        if(s.Drop.Y > s.Floor + 0.001f) return;
        s.Puddle = new Vector3(s.Drop.X, s.Floor + 0.0015f, s.Drop.Z);
        DripIntoPool(dripActor != 0 ? RemotePoolKey(dripActor, dripSpot) : dripSpot, new Vector3(s.Drop.X, s.Floor + 0.0012f, s.Drop.Z), 0.3f * s.Size, dripActor);   // (into the puddle under you)
        s.PuddleSize = 0.35f * s.Size;
        s.PuddleSink = 0;
        s.Stage = DripStage.Puddle;
        s.At = now;
    }
}
