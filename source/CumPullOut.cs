using System;
using System.Collections.Generic;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// A hole used long enough (Cum settings: Drips after) starts to drip - and, pulled out of, a thick rope of it stretches
// from the opening to the tip of what was in it: sagging, thinning in the middle as it's drawn out, until it snaps a
// little way off - each half hanging from its end a moment and drawn back; what's at the opening drips on as a stringy
// drip. A mess round the opening and round the tip as it comes out. Your own holes - the drips sent: pairs see them too.
public sealed partial class Plugin {
    private static readonly nint PullRopeSlot = 38;
    private const int PullPoints = 9;

    private readonly double[] holeUsed = new double[2];     // (how long each of your holes has been used - pussy, anus)
    private readonly nint[] holeGiver = new nint[2];         // (who's in it now - or was last)
    private readonly double[] holeLastIn = { -10, -10 };     // (when it was last in)
    private readonly bool[] holeWasIn = new bool[2];
    private readonly double[] holeNextDrip = new double[2];
    private double pullLastAt;

    // the rope (one at a time)
    private int pullHole = -1;                               // (-1 none)
    private nint pullGiver;
    private readonly StringBit[] pullRope = MakeStringBits(PullPoints);
    private float pullSeg, pullTipSeg, pullBreakAt;
    private bool pullMessDone;
    private bool pullBroken;
    private double pullStart, pullBrokeAt;
    private readonly Random pullRandom = new();

    /// <summary>Your holes as full as they've been used (a clean, or a new zone: empty again).</summary>
    private void ClearHoleUse() { holeUsed[0] = holeUsed[1] = 0; }

    private bool HoleFull(int hole) => CumDripAfter > 0 && holeUsed[hole] >= CumDripAfter;

    /// <summary>(The bone update) your holes' use counted; full ones dripping; one pulled out of - the rope.</summary>
    private unsafe void ApplyPullOut() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(pullLastAt > 0 ? now - pullLastAt : 0, 0, 0.05);
        pullLastAt = now;
        PlayRemoteHoleDrips();
        StepFillDrips(now);   // (a hole just filled - yours, or one here with no plugin of its own: dripping)
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) { pullHole = -1; return; }
        var me = self.Address;
        // which of your holes something's in now - and whose: paired in a DPS, and its tip past the opening (paired isn't
        // in - it's pulled out while the pair carries on)
        var inNow = new nint[2];
        foreach(var (from, on, which, hole) in dpsNow) {
            if(on != me || from == me || !ObjectAlive(from) || which is not (0 or 1) || DpsHand(which)) continue;   // (the list's the last frame's: gone since)
            if(!DpsHoleWorld(me, which, hole, out var opening, out var way) || !PenisTipWorld(from, true, out var tip, out _, bare: true)) continue;
            var depth = Vector3.Dot(tip - opening, SafeNormal(way, Vector3.UnitY));
            var off = Vector3.Distance(tip, opening);
            if(depth > -0.01f && off < 0.3f) inNow[which] = from;
            else if(holeWasIn[which]) holeGiver[which] = from;
        }
        for(var h = 0; h < 2; h++) {
            if(inNow[h] != 0) {
                if(!holeWasIn[h]) Log.Warning($"[pullout] hole {h}: in (used {holeUsed[h]:0.0} s of {CumDripAfter:0} s)");
                holeUsed[h] += dt;
                holeGiver[h] = inNow[h];
                holeLastIn[h] = now;
                holeWasIn[h] = true;
                // (back in before the rope snapped: it was a stroke coming out - gone again)
                if(pullHole == h && !pullBroken) pullHole = -1;
                // (full: the rope's stand-in made ahead of time, nothing on it - so it shows the moment it's pulled out)
                if(CumOn && HoleFull(h) && pullHole < 0) WarmPullRope(me, h);
            } else if(holeWasIn[h]) {
                // out: full - the rope at once (from where the tip leaves the opening)
                holeWasIn[h] = false;
                Log.Warning($"[pullout] hole {h}: out (used {holeUsed[h]:0.0} s - {(HoleFull(h) ? "full: the rope" : "not full yet")})");
                if(CumOn && HoleFull(h) && pullHole < 0) StartPullRope(me, h, holeGiver[h], now);
            }
            // (full: dripping - in use, and a while after)
            if(HoleFull(h) && now - holeLastIn[h] < 20 && now >= holeNextDrip[h] && !DripTestBusy && !StringDripOn && pullHole != h) {
                DripTestStart(h);
                HoleDripSent(h, false);
                holeNextDrip[h] = now + 4 + pullRandom.NextDouble() * 4;
            }
        }
        if(!CumOn) pullHole = -1;   // (turned off meanwhile: no rope - pairs are still told of the dripping, above)
        if(pullHole >= 0) StepPullRope(me, now, dt);
    }

    // (your hole dripping - sent: pairs show it on you, puddle and all)
    private int holeDripCount, holeDripHole;
    private bool holeDripStringy;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Who, int Hole, bool Stringy)> remoteHoleDrips = new();

    private void HoleDripSent(int hole, bool stringy) { holeDripCount++; holeDripHole = hole; holeDripStringy = stringy; }

    private string HoleDripState() => holeDripCount == 0 || SelfLalafell ? string.Empty :
        $",\"hd\":[{holeDripCount},{holeDripHole},{(holeDripStringy ? 1 : 0)}]";

    private void ReceiveHoleDrip(RemotePlayer remote, System.Text.Json.JsonElement d) {
        if(d.TryGetProperty("hd", out var hd) && hd.ValueKind == System.Text.Json.JsonValueKind.Array && hd.GetArrayLength() == 3 &&
           hd[0].NumInt32(out var count) && hd[1].NumInt32(out var hole) && hd[2].NumInt32(out var stringy)) {
            if(remote.HoleDrips >= 0 && count > remote.HoleDrips && remote.Owner != 0) {
                while(remoteHoleDrips.Count >= 32) remoteHoleDrips.TryDequeue(out _);   // (nobody taking them: the oldest go)
                remoteHoleDrips.Enqueue((remote.Owner, Math.Clamp(hole, 0, 1), stringy != 0));
            }
            remote.HoleDrips = count;
        } else if(remote.HoleDrips < 0) remote.HoleDrips = 0;
    }

    /// <summary>(The bone update) a pair's hole dripping: shown on them here.</summary>
    private void PlayRemoteHoleDrips() {
        while(remoteHoleDrips.TryDequeue(out var d)) {
            if(!config.Enabled || !ObjectAlive(d.Who) || DrawnLalafell(d.Who) || DpsHoleFor(d.Who, d.Hole) is not { Set: true }) continue;
            if(d.Stringy) StringDripFor(d.Who, d.Hole); else DripStartFor(d.Who, d.Hole);
        }
    }

    private void StartPullRope(nint me, int hole, nint giver, double now) {
        if(MyHole(hole) is not { Set: true } h || !DpsHoleWorld(me, hole, h, out var opening, out var way)) return;
        if(!ObjectAlive(giver) || !PenisTipWorld(giver, true, out var tip, out _, bare: true)) tip = opening;
        var outward = SafeNormal(-way, -Vector3.UnitY);
        var mouth = opening + outward * 0.003f;
        pullHole = hole;
        pullGiver = giver;
        pullBroken = false;
        pullStart = now;
        pullBreakAt = 0.06f + (float)pullRandom.NextDouble() * 0.08f;   // (6 to 14 cm off, it snaps)
        for(var i = 0; i < PullPoints; i++) {
            var p = Vector3.Lerp(mouth, tip, i / (float)(PullPoints - 1));
            pullRope[i].At = pullRope[i].Was = p;
        }
        pullSeg = MathF.Max(Vector3.Distance(mouth, tip) / (PullPoints - 1), 0.002f);
        pullTipSeg = pullSeg;
        pullMessDone = false;
    }

    /// <summary>The mess round the opening - once it's really out (not a stroke coming out and going back in).</summary>
    private void PullMess(nint me, Vector3 mouth, Vector3 outward, double now) {
        var thick = Math.Clamp(config.CumThickness, 0.4f, 2.5f);
        var ground = Root(me, out var rootAt, out _, out _) ? rootAt.Y : mouth.Y - 1f;
        var floor = CumFloor(mouth, me);
        var side = SafeNormal(Vector3.Cross(outward, Vector3.UnitY), Vector3.UnitX);
        var up = SafeNormal(Vector3.Cross(side, outward), Vector3.UnitY);
        for(var k = 0; k < 3; k++) {
            var a = (float)(pullRandom.NextDouble() * Math.PI * 2);
            var round = side * MathF.Cos(a) + up * MathF.Sin(a);
            MessPiece(mouth + outward * 0.014f + round * (0.006f + 0.01f * (float)pullRandom.NextDouble()), -outward * 0.9f, thick, floor, now);
        }
    }

    /// <summary>A bit of the mess: thrown at the skin from just off it - it lands where it's thrown, as a shot's does.</summary>
    private void MessPiece(Vector3 at, Vector3 speed, float thick, float floor, double now) {
        var p = FreeShotPiece();
        p.Stage = 1;
        p.From = pullGiver;   // (whose it is - a slot used before still had the last one's)
        p.At = at;
        p.Speed = speed;
        p.Size = thick * (0.45f + 0.35f * (float)pullRandom.NextDouble());
        p.Stretch = 1f;
        p.Floor = floor;
        p.Since = now;
        p.Streak = 1.1f + 0.5f * (float)pullRandom.NextDouble();
        cumShotUntil = Math.Max(cumShotUntil, now + 12);
    }

    private unsafe void StepPullRope(nint me, double now, float dt) {
        if(MyHole(pullHole) is not { Set: true } h || !DpsHoleWorld(me, pullHole, h, out var opening, out var way)) { pullHole = -1; return; }
        var outward = SafeNormal(-way, -Vector3.UnitY);
        var mouth = opening + outward * 0.003f;
        var tip = pullRope[^1].At;
        var tipKnown = ObjectAlive(pullGiver) && PenisTipWorld(pullGiver, true, out tip, out _, bare: true);
        if(!tipKnown) { tip = pullRope[^1].At; if(!pullBroken) Break(now); }
        // (the mess lands a frame after it's thrown: Customize+ on you known by then, for the skin it meets and the place it keeps there)
        if(!pullMessDone) {
            RecordPre(me);
            if(Array.IndexOf(deltaActors, me) < 0) deltaActors = [.. deltaActors, me];
            ShotSoon(me);
        }
        if(!pullMessDone && now - pullStart > 0.3) { pullMessDone = true; PullMess(me, mouth, outward, now); }
        if(dt > 0) {
            if(!pullBroken) {
                var far = Vector3.Distance(mouth, tip);
                // (drawn out as they part - a little slack, so it sags; held a moment however fast it's pulled out, and
                // never past a long way)
                pullSeg = MathF.Max(pullSeg, far * 1.06f / (PullPoints - 1));
                pullTipSeg = pullSeg;
                if((far > pullBreakAt && now - pullStart > 0.6) || far > 0.35f || now - pullStart > 6) Break(now);
            } else {
                // (the opening's half drawn back up; the tip's hangs and drips down a little, heavy at its end)
                pullSeg = MathF.Max(0.0008f, pullSeg * MathF.Exp(-dt * 1.6f));
                pullTipSeg = MathF.Min(0.011f, pullTipSeg + dt * 0.004f);
            }
            Verlet(pullRope, dt, 0.97f);
            for(var pass = 0; pass < 10; pass++) {
                pullRope[0].At = mouth;
                if(tipKnown) pullRope[^1].At = tip;
                if(!pullBroken) for(var i = 0; i + 1 < PullPoints; i++) Tie(pullRope[i], pullRope[i + 1], pullSeg, false);
                else {
                    // (two halves: one from the opening, one from the tip - nothing between them)
                    for(var i = 0; i < 4; i++) Tie(pullRope[i], pullRope[i + 1], pullSeg, i == 0);
                    for(var i = PullPoints - 1; i > 5; i--) Tie(pullRope[i], pullRope[i - 1], pullTipSeg, i == PullPoints - 1);
                }
            }
            pullRope[0].At = pullRope[0].Was = mouth;
            if(tipKnown) { pullRope[^1].At = tip; pullRope[^1].Was = tip; }
        }
        // (each half fading: the opening's quickly - it drips on as a stringy drip - the tip's after hanging a while)
        var holeFade = pullBroken ? 1f - (float)Math.Clamp((now - pullBrokeAt) / 1.4, 0, 1) : 1f;
        var tipFade = pullBroken ? 1f - (float)Math.Clamp((now - pullBrokeAt - 2.5) / 1.5, 0, 1) : 1f;
        if(pullBroken && holeFade <= 0f && !StringDripOn) { StringDripStart(pullHole); HoleDripSent(pullHole, true); }
        if(pullBroken && holeFade <= 0f && tipFade <= 0f) { pullHole = -1; return; }
        DrawPullRope(me, mouth, holeFade, tipFade);
    }

    /// <summary>The rope's stand-in made and kept ready (nothing showing) while a full hole's in use.</summary>
    private void WarmPullRope(nint me, int hole) {
        if(MyHole(hole) is not { Set: true } h || !DpsHoleWorld(me, hole, h, out var opening, out _)) return;
        for(var i = 0; i < PullPoints; i++) pullRope[i].At = pullRope[i].Was = opening;
        DrawPullRope(me, opening, 0f, 0f);
    }

    private void Break(double now) {
        pullBroken = true;
        pullBrokeAt = now;
        // (the middle point given to neither half: each half's end where it snapped)
        pullRope[4].At = pullRope[4].Was = Vector3.Lerp(pullRope[3].At, pullRope[4].At, 0.5f);
    }

    /// <summary>The rope on its stand-in: two of the cum model's tubes end to end (after it snaps: one each half) - thick
    /// at the ends, thin where it's drawn out; the rest folded away.</summary>
    private unsafe void DrawPullRope(nint me, Vector3 mouth, float holeFade, float tipFade) {
        WantLeashActor(me, PullRopeSlot, CumShotLook);
        var actor = LeashActorOf(me, PullRopeSlot);
        if(actor == 0) return;
        var pose = MinionPose(actor, out var skeleton);
        if(pose == null || skeleton == null) return;
        var ready = StandInChecked(me, PullRopeSlot);
        if(((GameObjectStruct*)actor)->DrawObject is var shown && shown != null) {
            if(shown->IsVisible != ready) shown->IsVisible = ready;
            var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)shown;
            var solid = CumSolid;
            if(MathF.Abs(model->GetTransparency() - solid) > 0.005f) model->SetTransparency(solid);
        }
        PlaceStandIn(actor, skeleton, mouth, 3f);
        var root = skeleton->Transform;
        var standAt = (Vector3)root.Position;
        var toModel = Quaternion.Inverse(root.Rotation);
        var standScale = MathF.Max(root.Scale.Y, 0.01f);
        CameraPosition(out var camera);
        var thick = Math.Clamp(config.CumThickness, 0.4f, 2.5f);
        var drawn = MathF.Max(pullSeg * (PullPoints - 1), 0.001f);
        var thin = Math.Clamp(MathF.Sqrt(0.025f / (drawn + 0.025f)), 0.22f, 1f);
        float Width(int i) {
            var t = MathF.Abs(i / (float)(PullPoints - 1) - 0.5f) * 2f;   // (0 the middle, 1 the ends)
            return (thin + (1.05f - thin) * t * t) * thick * (i <= 4 ? holeFade : tipFade);
        }
        void Tube(int tube, int first, int step, int count) {
            for(var k = 0; k < StrandPoints; k++) {
                var i = first + Math.Min(k, count - 1) * step;
                var p = pullRope[i].At;
                var next = pullRope[Math.Clamp(i + step, 0, PullPoints - 1)].At;
                var back = pullRope[Math.Clamp(i - step, 0, PullPoints - 1)].At;
                var along = SafeNormal(next - back, -Vector3.UnitY);
                if(k == StrandPoints - 1) along = SafeNormal(p - back, -Vector3.UnitY);
                var up = camera - p;
                up -= along * Vector3.Dot(up, along);
                up = SafeNormal(up, Vector3.Cross(along, Vector3.UnitX));
                var across = Vector3.Cross(up, along);
                var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
                PutStrandBone(pose, tube * 5 + k, standAt, toModel, standScale, p, turn, MathF.Max(Width(i), 0.0001f), k);
            }
        }
        Tube(0, 0, 1, 5);                                // (from the opening out)
        Tube(1, PullPoints - 1, -1, pullBroken ? 4 : 5);  // (from the tip back - snapped: its own four)
        FoldTubes(pose, 2, standAt, toModel, standScale, mouth);
        FoldBlobs(pose, 0, standAt, toModel, standScale, mouth);
    }
}
