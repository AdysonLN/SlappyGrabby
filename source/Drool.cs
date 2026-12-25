using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The existing model reserves slots 4 and 5 for Thin film. Hide all unused
// geometry and simulate a single film strand on the tongue tip or lower lip.
public sealed partial class Plugin {
    internal const string DroolType = "drool2";
    private static readonly nint DroolSlot = 47;
    private const int DroolDrops = 16, DroolStrands = 6, DroolPoints = 8;
    private const float DroolSpacing = 0.0125f;   // (the model's: a strand bone every 1.25 cm)
    private const string DroolLook = DroolType + "/clear";
    private const float FilmSpeed = 1.4f;
    private const int FilmSlot = 4;

    internal sealed class DroolStrand {
        public readonly Vector3[] Offsets = new Vector3[DroolPoints];
        public readonly Vector3[] Bend = new Vector3[DroolPoints];
        public readonly Vector3[] BendRate = new Vector3[DroolPoints];
        public bool On;
        public float Seg, Mass, SnapAt, Pinch, Width, Lifetime;
        public double Start, BrokeAt;
    }
    internal sealed class DroolDrop { public bool On, Down; public Vector3 At, Speed; public float Size, Floor; public double Since; }

    // Each face owns its simulation. Stand-ins are already keyed by (actor, slot).
    internal sealed class DroolRun {
        public readonly DroolStrand[] Strands = MakeDroolStrands();
        public readonly DroolDrop[] Drops = MakeDroolDrops();
        public double LastAt, NextStrand, FloorAt, SimAt;
        public Vector3 Anchor, Velocity, StepAnchor;
        public float Floor = float.NaN;
    }
    private readonly Random droolRandom = new();

    internal static DroolStrand[] MakeDroolStrands() { var a = new DroolStrand[DroolStrands]; for(var i = 0; i < a.Length; i++) a[i] = new DroolStrand(); return a; }
    internal static DroolDrop[] MakeDroolDrops() { var a = new DroolDrop[DroolDrops]; for(var i = 0; i < a.Length; i++) a[i] = new DroolDrop(); return a; }

    /// <summary>(The bone update, after the faces) the strands and drops a frame on, onto the stand-in.</summary>
    private void ApplyDrool() {
        var now = clock.Elapsed.TotalSeconds;
        if(posedDroolPick is { } pick && pick.Preview.FacePosed) DrawDrool(pick.Actor, pick.Preview, pick);
        foreach(var (who, face) in faceMoods) {
            if(posedDroolPick?.Actor == who) { face.Drool = null; continue; }
            DrawDrool(who, face, null);
        }

        void DrawDrool(nint who, FaceMood face, DroolPick? picker) {
            if(!config.Enabled || !face.DroolWanted || !face.FacePosed || face.Mouth || face.KissHide > .01f ||
               !ObjectAlive(who) || (DrawnLalafell(who) && !face.Idle)) { face.Drool = null; return; }   // (a Lalafell: an idle face's - silly, not a DPS's)
            if(face.Drool == null && (!face.In && !face.Idle || face.Show < .45f)) return;   // (an idle face's drool too: IdleFace.cs)
            // (only close by and on the screen: within 4 m of the camera to start - kept to 4.5 m once going, so it
            // doesn't flicker at the edge)
            if(picker == null && !DroolSeen(who, face.Drool != null)) { face.Drool = null; return; }
            var extended = face.Motion.TongueMix > .05f;
            if(!DroolAnchor(who, extended, picker, out var tip)) { face.Drool = null; return; }
            var run = face.Drool ??= new DroolRun { NextStrand = now + .3, SimAt = now, LastAt = now, Anchor = tip, StepAnchor = tip };
            if(!face.In && !face.Idle && Array.TrueForAll(run.Strands, s => !s.On) && Array.TrueForAll(run.Drops, d => !d.On)) {
                face.Drool = null;
                return;
            }
            ApplyDroolFor(who, run, now, !face.In && !face.Idle, tip);   // (an idle face keeps dripping: it isn't stopping)
        }
    }

    private const float DroolWithin = 4f, DroolKeptWithin = 4.5f;

    /// <summary>Drool is drawn: their head within 4 m of the camera (4.5 m once it's going) and them on the screen - never
    /// yours in first person.</summary>
    private bool DroolSeen(nint who, bool going) {
        // (yours, in first person: the camera's in your head - none)
        if(!Client.IsGPosing && SelfActor()?.Address == who && FirstPersonCamera()) return false;
        if(!Root(who, out var at, out _, out var size) || !CameraPosition(out var camera)) return false;
        var head = at + Vector3.UnitY * (1.5f * Math.Clamp(size.Y, 0.3f, 3f));
        if(Vector3.Distance(camera, head) > (going ? DroolKeptWithin : DroolWithin)) return false;
        return !OffScreen(who);
    }

    private unsafe void ApplyDroolFor(nint who, DroolRun run, double now, bool stopping, Vector3 tip) {
        var droolStrands = run.Strands;
        var droolDrops = run.Drops;
        var size = Root(who, out _, out _, out var rootSize) ? Math.Clamp(rootSize.Y, 0.3f, 3f) : 1f;
        if(float.IsNaN(run.Floor) || now - run.FloorAt > 0.5) { run.Floor = CumFloor(tip, who); run.FloorAt = now; }
        AdvanceDrool(run, now, stopping, tip, size);

        // onto the stand-in
        WantLeashActor(who, DroolSlot, DroolLook);
        var actor = LeashActorOf(who, DroolSlot);
        if(actor == 0) return;
        var pose = MinionPose(actor, out var skeleton);
        if(pose == null || skeleton == null) return;
        var ready = StandInChecked(who, DroolSlot);
        if(((GameObjectStruct*)actor)->DrawObject is var shown && shown != null) {
            if(shown->IsVisible != ready) shown->IsVisible = ready;
            var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)shown;
            // Material alpha alone renders solid in game. Use the original character fade for translucency.
            const float fade = 0.70f;
            if(MathF.Abs(model->GetTransparency() - fade) > 0.005f) model->SetTransparency(fade);
        }
        PlaceStandIn(actor, skeleton, tip, 2f);
        var root = skeleton->Transform;
        var standAt = (Vector3)root.Position;
        var toModel = Quaternion.Inverse(root.Rotation);
        var standScale = MathF.Max(root.Scale.Y, 0.01f);
        for(var k = 0; k < DroolDrops; k++) {
            var d = droolDrops[k];
            if(!d.On) { PutShotBone(pose, k, standAt, toModel, standScale, tip, Quaternion.Identity, new Vector3(0.0001f)); continue; }
            if(!d.Down) {
                var way = SafeNormal(d.Speed, -Vector3.UnitY);
                // A just-detached bead rounds out in flight, keeping the same volume.
                var age = (float)(now - d.Since);
                var longer = 1f + .72f * MathF.Exp(-age * 16f) * MathF.Cos(age * 37f);
                var radius = d.Size / MathF.Sqrt(longer);
                PutShotBone(pose, k, standAt, toModel, standScale, d.At, FromTo(Vector3.UnitZ, way), new Vector3(radius, radius, d.Size * longer));
            } else {
                var into = (float)(now - d.Since);
                var grow = (1f - .55f * MathF.Exp(-into * 30f)) * Math.Clamp((1.4f - into) / .8f, 0f, 1f);
                PutShotBone(pose, k, standAt, toModel, standScale, d.At, Quaternion.Identity, new Vector3(d.Size * 1.8f, d.Size * .14f, d.Size * 1.8f) * MathF.Max(grow, .001f));
            }
        }
        CameraPosition(out var camera);
        for(var t = 0; t < DroolStrands; t++) {
            var s = droolStrands[t];
            for(var k = 0; k < DroolPoints; k++) {
                var bone = DroolDrops + t * DroolPoints + k;
                if(!s.On) { PutDroolBone(pose, bone, standAt, toModel, standScale, tip, Quaternion.Identity, 0.0001f, k); continue; }
                // Every ring follows this frame's attachment, even between physics steps.
                var p = tip + s.Offsets[k];
                var along = SafeNormal(s.Offsets[Math.Min(k + 1, DroolPoints - 1)] - s.Offsets[Math.Max(k - 1, 0)], -Vector3.UnitY);
                var up = camera - p;
                up -= along * Vector3.Dot(up, along);
                up = SafeNormal(up, Vector3.Normalize(Vector3.Cross(along, MathF.Abs(along.X) < .9f ? Vector3.UnitX : Vector3.UnitY)));
                var across = Vector3.Cross(up, along);
                var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
                PutDroolBone(pose, bone, standAt, toModel, standScale, p, turn, DroolRadius(s, k, now) * size, k);
            }
        }
    }

    // At the lip a broad attachment, then a thinning thread and a narrow neck just
    // above the bead. After separation the remnant contracts back to the attachment.
    internal static float DroolRadius(DroolStrand s, int k, double now) {
        var growth = Math.Clamp((float)(now - s.Start) / .32f, .06f, 1f);
        var recoil = s.BrokeAt < 0 ? 0f : Math.Clamp((float)(now - s.BrokeAt) / .23f, 0, 1);
        var length = Math.Clamp(s.Seg * (DroolPoints - 1) / s.SnapAt, 0, 1);
        // The new profiles already taper. Keep the end continuous with the body
        // until the very last part of the stretch, then pinch just above it.
        var body = 1.08f - .28f * length;
        var scale = k switch {
            0 => 1f,
            1 => .5f + .5f * body,
            DroolPoints - 3 => body * (1f - .27f * s.Pinch),
            DroolPoints - 2 => body * (1f - .96f * s.Pinch),
            DroolPoints - 1 => s.BrokeAt >= 0 ? .18f : DroolEndScale(s),
            _ => body
        };
        return MathF.Max(.001f, s.Width * growth * scale * (1 - recoil * recoil));
    }

    internal static float DroolEndScale(DroolStrand s) => .74f + .26f * s.Mass;

    private void StartDroolStrand(DroolRun run, double time, float size) {
        var s = run.Strands[FilmSlot];
        s.On = true;
        s.Start = time;
        s.BrokeAt = -1;
        s.Pinch = 0;
        s.Lifetime = (6f + 2f * droolRandom.NextSingle()) / FilmSpeed;
        s.SnapAt = (.034f + .022f * droolRandom.NextSingle()) * size;
        s.Width = .95f + .12f * droolRandom.NextSingle();
        Array.Clear(s.Offsets);
        Array.Clear(s.Bend);
        Array.Clear(s.BendRate);
        run.NextStrand = double.PositiveInfinity;
    }

    internal static void StretchDrool(DroolStrand s, double elapsed, float size) {
        var age = Math.Clamp((float)elapsed / s.Lifetime, 0f, 1f);
        var t = Math.Clamp((age - .025f) / .975f, 0f, 1f);
        var extension = .74f * (1f - (1f - t) * (1f - t) * (1f - t)) + .26f * t * t * t * t;
        var start = .00105f * size;
        s.Seg = (start + (s.SnapAt - start) * extension) / (DroolPoints - 1);
        s.Mass = MathF.Min(1f, .04f + 2.4f * age);
        s.Pinch = MathF.Max(0f, 1f - (1f - age) / .08f);
    }

    // Work in a translating frame with gravity still pointing down. Filter the
    // attachment velocity, then limit the acceleration passed to the film.
    internal static Vector3 DroolLoad(DroolRun run, Vector3 anchor, float size, float dt) {
        var velocity = (anchor - run.StepAnchor) / dt;
        run.StepAnchor = anchor;
        var limit = 1.5f * size;
        if(velocity.LengthSquared() > limit * limit) velocity = Vector3.Normalize(velocity) * limit;
        var change = (velocity - run.Velocity) * (1f - MathF.Exp(-dt * 24f));
        run.Velocity += change;
        var load = (change / dt + 1.5f * run.Velocity) / (9.81f * size);
        var side = new Vector3(load.X, 0, load.Z);
        var target = -.32f * side / MathF.Sqrt(.64f + side.LengthSquared());
        target.Y = .045f * MathF.Tanh(load.Y);
        return target;
    }

    // Damped slopes keep the film continuous. The heavier end responds later.
    // Vertical motion changes length slightly and cannot flip the strand over.
    internal static void BendDrool(DroolStrand s, Vector3 load, float clearance, float dt) {
        for(var i = 1; i < DroolPoints; i++) {
            var t = i / (DroolPoints - 1f);
            var frequency = 32f - 15f * t * s.Mass;
            var target = s.BrokeAt >= 0 ? Vector3.Zero : load * (.52f + .48f * t);
            s.BendRate[i] += ((target - s.Bend[i]) * frequency * frequency - 1.65f * frequency * s.BendRate[i]) * dt;
            var bend = s.Bend[i] += s.BendRate[i] * dt;
            var direction = Vector3.Normalize(new Vector3(bend.X, -1, bend.Z));
            var next = s.Offsets[i - 1] + direction * (s.Seg * (1f + bend.Y));
            next.Y = MathF.Max(next.Y, -clearance);
            s.Offsets[i] = next;
        }
    }

    private void AdvanceDrool(DroolRun run, double now, bool stopping, Vector3 tip, float size) {
        const double step = 1.0 / 120;
        const float dt = (float)step;
        var elapsed = now - run.LastAt;
        if(elapsed > .12 || Vector3.DistanceSquared(tip, run.Anchor) > .25f * size * size) {
            // A redraw or teleport must not stretch a strand across the scene.
            foreach(var strand in run.Strands) strand.On = false;
            run.StepAnchor = tip;
            run.Velocity = Vector3.Zero;
            run.SimAt = now;
            run.NextStrand = now + .18;
        }
        while(run.SimAt + step <= now) {
            var time = run.SimAt += step;
            var fraction = (float)Math.Clamp((time - run.LastAt) / Math.Max(elapsed, .00001), 0, 1);
            var anchor = Vector3.Lerp(run.Anchor, tip, fraction);
            var load = DroolLoad(run, anchor, size, dt);
            if(!stopping && time >= run.NextStrand) StartDroolStrand(run, time, size);
            foreach(var d in run.Drops) {
                if(!d.On) continue;
                if(d.Down) { if(time - d.Since > 1.4) d.On = false; continue; }
                d.Speed.Y -= 9.81f * dt;
                d.At += d.Speed * dt;
                if(d.At.Y <= d.Floor + .001f) { d.Down = true; d.Since = time; d.At.Y = d.Floor + .0012f; }
                else if(time - d.Since > 4) d.On = false;
            }
            foreach(var s in run.Strands) {
                if(!s.On) continue;
                if(s.BrokeAt >= 0) {
                    if(time - s.BrokeAt >= .23) { s.On = false; continue; }
                    s.Seg *= .87f;
                } else StretchDrool(s, time - s.Start, size);
                if(stopping) s.Pinch = MathF.Max(s.Pinch, Math.Clamp((float)(time - s.Start), 0, 1));
                var previous = s.Offsets[^1];
                BendDrool(s, load, MathF.Max(0, anchor.Y - run.Floor - .001f), dt);
                if(s.BrokeAt >= 0 || s.Pinch < 1) continue;
                s.BrokeAt = time;
                run.NextStrand = time + .25;
                var end = s.Offsets[^1];
                var velocity = run.Velocity * .35f + (end - previous) / dt;
                if(velocity.LengthSquared() > .36f * size * size) velocity = Vector3.Normalize(velocity) * (.6f * size);
                var drop = Array.Find(run.Drops, d => !d.On);
                if(drop == null) continue;
                drop.On = true; drop.Down = false;
                drop.Speed = velocity - .055f * Vector3.UnitY;
                // Match the volume and widest ring of Thin film in build-drool.mjs.
                var endScale = DroolEndScale(s) * size * s.Width;
                drop.Size = .508f * endScale;
                drop.At = anchor + end + SafeNormal(end - s.Offsets[^2], -Vector3.UnitY) * (.00165f * endScale);
                drop.Floor = run.Floor;
                drop.Since = time;
            }
        }
        run.LastAt = now;
        run.Anchor = tip;
    }

    /// <summary>A strand bone: its ring (k along the model, every 1.25 cm along +Z) on the point - as PutFluidTubeBone.</summary>
    internal static unsafe void PutDroolBone(hkaPose* pose, int bone, Vector3 standAt, Quaternion toModel, float standScale, Vector3 point, Quaternion turn, float grow, int ring) {
        var index = LeashBoneN(pose, bone);
        var b = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(b == null) return;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        var at = point - Vector3.Transform(new Vector3(0, 0, ring * DroolSpacing) * grow, turn);
        var world = at + Vector3.Transform(boneRest * grow, turn);
        var tr = Vector3.Transform(world - standAt, toModel) / standScale;
        var q = Quaternion.Normalize(toModel * turn * boneRestTurn);
        if(!float.IsFinite(tr.X + tr.Y + tr.Z + q.W)) return;
        b->Translation.X = tr.X; b->Translation.Y = tr.Y; b->Translation.Z = tr.Z; b->Translation.W = 1;
        b->Rotation.X = q.X; b->Rotation.Y = q.Y; b->Rotation.Z = q.Z; b->Rotation.W = q.W;
        b->Scale.X = b->Scale.Y = b->Scale.Z = grow / standScale; b->Scale.W = 1;
    }
}
