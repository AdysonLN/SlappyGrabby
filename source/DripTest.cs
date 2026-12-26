using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The drip test (Test Toy settings): a click and it drips out of the spot picked - on your screen only. One stand-in of
// the plugin's own (LeashFiles/m8146b0001_drip.mdl, on the leash's skeleton) carries three sets of pieces, each its own
// bones: a drip on two (its head stays at the opening, its tail hangs and runs down), a drop on one, a puddle on one.
// Each set goes round: tucked away inside - out at the opening - hangs, longer and thinner - lets go of a drop - the drop
// falls to the floor (the game's own ground, as the chains find it) - a puddle there that spreads, then sinks away -
// and back inside, waiting. Nothing sticks to the skin yet: the test is the look - the pieces, the material, the motion.
internal sealed class Drips(Settings mainConfig, ActorSettings whose, HoleSpots holeSpots, Scene scene, Names names,
    FluidLooks fluidLooks, Puddles puddles, Strings strings, PropModels propModels, Func<nint, nint, bool> standInChecked,
    Func<nint, bool> isActor, Func<nint, RemotePlayer?> remoteFor) {
    internal const string DripType = "drip";
    private string DripLook => LookKey(DripType, "silver", whose.Yours().CumColor);

    private const float DripCapsuleLength = 0.02f;

    private enum DripStage { Idle, Out, Hang, Snap, Fall, Puddle, Sink }

    private sealed class DripSet {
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

    private sealed class Run {
        public readonly DripSet[] Sets = { new(), new(), new() };
        public bool Yours;   // (in GPose even your own actor can drip with its own look and puddle)
        public int Spot;
        public double Until;   // (the stand-in kept till then)
        public int Starts;
        public double NextStart;
        public bool Busy => Starts > 0 || Array.Exists(Sets, s => s.Stage != DripStage.Idle);
    }

    private readonly Dictionary<nint, Run> runs = ByAddress.Map<Run>();
    private int dripSpot;   // (the last spot picked, for Keep dripping on its own)
    private bool dripLoop;
    private double dripLastAt;
    private readonly Random dripRandom = new();

    internal bool DripLoop => dripLoop;
    internal void LoopDrips(bool on) => dripLoop = on;

    /// <summary>The button: a few drips out of the spot, one after another.</summary>
    internal void DripTestStart(int spot) => DripStartFor(0, spot);

    internal void DripTestStop() {
        dripLoop = false;
        if(SelfActor() is { } self) runs.Remove(self.Address);
    }

    internal void CleanDrips() {
        dripLoop = false;
        runs.Clear();
    }

    private bool Busy(nint who) => runs.TryGetValue(who, out var run) && run.Busy;
    internal bool DripTestBusy => dripLoop || (runs.Count != 0 && SelfActor() is { } self && Busy(self.Address));

    // (an idle stand-in kept for the next drops gives way before anybody still dripping)
    private Run? RunFor(nint who, nint me) {
        if(runs.TryGetValue(who, out var run)) return run;
        if(runs.Count >= Strings.MostRuns) {
            foreach(var (actor, other) in runs) {
                if(other.Busy || (actor == me && dripLoop)) continue;
                runs.Remove(actor);
                break;
            }
            if(!Strings.MakeRoom(runs, who, me)) return null;
        }
        return runs[who] = new Run();
    }

    private void DripStartFor(nint actor, int spot) {
        if(SelfActor() is not { } self) return;
        var me = self.Address;
        var who = actor == 0 ? me : actor;
        if(actor != 0 && (Busy(who) || (who == me && dripLoop))) return;
        if(RunFor(who, me) is not { } run) return;
        run.Yours = actor == 0;
        run.Spot = Math.Clamp(spot, 0, 1);
        if(run.Yours) dripSpot = run.Spot;
        run.Starts = 3;
        run.NextStart = clock.Elapsed.TotalSeconds;
        run.Until = run.NextStart + 15;
    }

    /// <summary>(The bone update, after the DPS) the drips moved on a frame and put on each stand-in's bones.</summary>
    internal void ApplyDripTest() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(dripLastAt > 0 ? now - dripLastAt : 0, 0, 0.05);
        dripLastAt = now;
        if(runs.Count == 0 && !dripLoop) return;
        if(!whose.Yours().Enabled || !mainConfig.CumOn || SelfActor() is not { } self) { CleanDrips(); return; }
        var me = self.Address;
        if(dripLoop && !runs.ContainsKey(me) && RunFor(me, me) is { } mine) {
            mine.Yours = true;
            mine.Spot = dripSpot;
        }
        foreach(var (who, run) in runs) {
            var loop = who == me && dripLoop;
            if(loop) run.Until = now + 10;
            if((now > run.Until && !run.Busy) || !Presence.Has(who) || (run.Yours ? who != me || SelfLalafell : DrawnLalafell(who))) {
                if(loop) dripLoop = false;
                runs.Remove(who);
                continue;
            }
            Step(run, who, loop, now, dt);
        }
    }

    private void Step(Run run, nint who, bool loop, double now, float dt) {
        propModels.Want(who, FluidSlots.Drip, run.Yours ? DripLook : LookKey(DripType, "silver", fluidLooks.StyleOf(who).Color));   // (theirs: their colour)
        if(!StandInFrame.Find(propModels.Of(who, FluidSlots.Drip), out var stand)) return;
        if(!Root(who, out var rootAt, out var bodyTurn, out var bodyScale)) return;
        var size = Math.Clamp(MathF.Max(bodyScale.Y, 0.3f), 0.3f, 3f);
        // the spot: where it opens, which way is out
        if((run.Yours ? HoleIn(whose.Yours(), run.Spot) : holeSpots.For(who, run.Spot)) is not { Set: true } hole || !holeSpots.World(who, run.Spot, hole, out var opening, out var way)) return;
        var outward = SafeNormal(-way, -Vector3.UnitY);
        var mouth = opening + outward * 0.004f * size;
        var tucked = opening - outward * 0.01f * size;
        var gravity = new Vector3(0, -9.8f, 0);

        // (new drips: started one after another, a little apart - or, kept going, whenever a set's free and its wait's over)
        foreach(var s in run.Sets) {
            if(s.Stage != DripStage.Idle) continue;
            var go = false;
            if(run.Starts > 0 && now >= run.NextStart) { go = true; run.Starts--; run.NextStart = now + 0.5 + dripRandom.NextDouble() * 0.6; }
            else if(loop && run.Starts == 0 && now >= s.Wait) go = true;
            if(!go) continue;
            s.Stage = DripStage.Out;
            s.At = now;
            s.Size = (0.8f + (float)dripRandom.NextDouble() * 0.5f) * Math.Clamp(fluidLooks.StyleOf(who).Thickness, 0.4f, 2.5f);
            s.Most = (0.035f + (float)dripRandom.NextDouble() * 0.035f) * size * s.Size;
            s.Length = 0;
            s.Width = 1f;
            s.Tail = mouth;
            s.TailSpeed = Vector3.Zero;
        }

        foreach(var s in run.Sets) {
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
                    StepDrop(s, run.Yours ? 0 : who, run.Spot, gravity, dt, now);
                    if(t > 0.3f && s.Stage == DripStage.Snap) s.Stage = DripStage.Fall;
                    break;
                case DripStage.Fall:
                    StepDrop(s, run.Yours ? 0 : who, run.Spot, gravity, dt, now);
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
        stand.Show(standInChecked(who, FluidSlots.Drip));
        stand.Fade(CumSolid);   // (the slider: 1 solid)
        stand.Place(rootAt, 2f);
        void Put(int bone, Vector3 at, Quaternion turn, float grow) => PutTubeBone(stand, bone, 0f, at, turn, MathF.Max(grow, 0.0001f), 0);
        for(var k = 0; k < 3; k++) {
            var s = run.Sets[k];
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
    private void StepDrop(DripSet s, nint actor, int spot, Vector3 gravity, float dt, double now) {
        s.DropSpeed += gravity * dt;
        s.Drop += s.DropSpeed * dt;
        if(s.Drop.Y > s.Floor + 0.001f) return;
        s.Puddle = new Vector3(s.Drop.X, s.Floor + 0.0015f, s.Drop.Z);
        puddles.DripIntoPool(actor != 0 ? puddles.RemotePoolKey(actor, spot) : spot, new Vector3(s.Drop.X, s.Floor + 0.0012f, s.Drop.Z), 0.3f * s.Size, actor);
        s.PuddleSize = 0.35f * s.Size;
        s.PuddleSink = 0;
        s.Stage = DripStage.Puddle;
        s.At = now;
    }

    // (your hole dripping - sent: pairs show it on you, puddle and all)
    private int holeDripCount, holeDripHole;
    private bool holeDripStringy;
    private readonly ConcurrentQueue<(nint Who, int Hole, bool Stringy)> remoteHoleDrips = new();

    internal void HoleDripSent(int hole, bool stringy) { holeDripCount++; holeDripHole = hole; holeDripStringy = stringy; }

    internal string HoleDripState() => holeDripCount == 0 || SelfLalafell ? string.Empty :
        $",\"hd\":[{holeDripCount},{holeDripHole},{(holeDripStringy ? 1 : 0)}]";

    internal void ReceiveHoleDrip(RemotePlayer remote, System.Text.Json.JsonElement d) {
        if(d.TryGetProperty("hd", out var hd) && hd.ValueKind == System.Text.Json.JsonValueKind.Array && hd.GetArrayLength() == 3 &&
           hd[0].NumInt32(out var count) && hd[1].NumInt32(out var hole) && hd[2].NumInt32(out var stringy)) {
            if(remote.Liquids.HoleDrips >= 0 && count > remote.Liquids.HoleDrips && remote.Owner != 0) {
                while(remoteHoleDrips.Count >= 32) remoteHoleDrips.TryDequeue(out _);   // (nobody taking them: the oldest go)
                remoteHoleDrips.Enqueue((remote.Owner, Math.Clamp(hole, 0, 1), stringy != 0));
            }
            remote.Liquids.HoleDrips = count;
        } else if(remote.Liquids.HoleDrips < 0) remote.Liquids.HoleDrips = 0;
    }

    /// <summary>(The bone update) a pair's hole dripping: shown on them here.</summary>
    internal void PlayRemoteHoleDrips() {
        while(remoteHoleDrips.TryDequeue(out var d)) {
            if(!whose.Yours().Enabled || !Presence.Has(d.Who) || DrawnLalafell(d.Who) || holeSpots.For(d.Who, d.Hole) is not { Set: true }) continue;
            if(d.Stringy) strings.StringDripFor(d.Who, d.Hole); else DripStartFor(d.Who, d.Hole);
        }
    }

    private readonly ConcurrentDictionary<nint, bool[]> gposeFilled = ByAddress.Shared<bool[]>();   // (a GPose actor's pussy / anus: came in)

    internal bool GposeActorFilled(nint actor) => actor != 0 && gposeFilled.TryGetValue(actor, out var f) && (f[0] || f[1]);

    internal int PushOutHole(nint actor) => gposeFilled.TryGetValue(actor, out var f) ? (f[1] ? 1 : 0) : -1;

    internal void ActorPushedOut(nint actor, int hole) {
        if(gposeFilled.TryGetValue(actor, out var f)) f[hole] = false;
        FillDripStop(actor, hole);
    }

    internal void ForgetFills() {
        gposeFilled.Clear();
        fillDrips.Clear();
    }

    /// <summary>Whoever this one's in now - their pussy or anus filled, and dripping from it a while (yours: done where
    /// you're filled; a pair's: their own plugin drips theirs and sends it - GPose, or no plugin of their own: here).</summary>
    internal void MarkGposeFilled(nint giver) {
        if(giver == 0) return;
        var me = SelfActor()?.Address ?? 0;
        foreach(var (from, on, which, _) in scene.Dps) {
            if(from != giver || on == giver || which is not (0 or 1) || (on == me && !Client.IsGPosing)) continue;   // (GPose: whoever's yours as posed too - kept by actor)
            if(Client.IsGPosing || isActor(on)) gposeFilled.GetOrAdd(on, _ => new bool[2])[which] = true;   // (an actor of yours, out of GPose: kept the same way)
            else if(remoteFor(on) != null) continue;
            FillDripStart(on, which);
            Log.Event("fill", $"{names.Who(on)}: hole {which} filled");
        }
    }

    // ---------------------------------------------------------------- filled: it drips out a while after

    private const double FillDripFor = 60;
    private readonly ConcurrentDictionary<(nint Actor, int Hole), (double Until, double Next)> fillDrips = ByAddress.Shared<(nint Actor, int Hole), (double Until, double Next)>(k => k.Actor);
    private readonly Random fillRandom = new();

    /// <summary>A hole just filled: it drips - now, and every few seconds for a minute (till it's pushed out).</summary>
    internal void FillDripStart(nint actor, int hole) {
        if(actor == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        fillDrips[(actor, hole)] = (now + FillDripFor, now + 1.5);
    }

    internal void FillDripStop(nint actor, int hole) => fillDrips.TryRemove((actor, hole), out _);

    /// <summary>(The bone update) the filled holes dripping, one at a time per person.</summary>
    internal void StepFillDrips(double now, bool flooding, int ropeHole) {
        if(fillDrips.IsEmpty) return;
        var me = SelfActor()?.Address ?? 0;
        foreach(var (key, (until, next)) in fillDrips) {
            if(now > until || !whose.Yours().Enabled || (key.Actor != me && !Presence.Has(key.Actor))) { fillDrips.TryRemove(key, out _); continue; }
            if(now < next || Busy(key.Actor) || (key.Actor == me && dripLoop) || strings.On(key.Actor == me ? 0 : key.Actor) || flooding || (key.Actor == me && ropeHole == key.Hole)) continue;
            if(key.Actor == me && !Client.IsGPosing) {
                if(SelfLalafell || HoleIn(whose.Yours(), key.Hole) is not { Set: true }) { fillDrips.TryRemove(key, out _); continue; }
                DripTestStart(key.Hole);
                HoleDripSent(key.Hole, false);   // (sent: your pairs see yours)
            } else {
                if(DrawnLalafell(key.Actor) || holeSpots.For(key.Actor, key.Hole) is not { Set: true }) { fillDrips.TryRemove(key, out _); continue; }
                DripStartFor(key.Actor, key.Hole);
            }
            fillDrips[key] = (until, now + 4 + fillRandom.NextDouble() * 4);
        }
    }
}
