using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using SlappyProps;

namespace GrabbySlappy;

// Smoke off a lit cigarette's tip, a drag blown out, a vape's cloud, the bubbles in a fizzy drink: puffs, each a flat picture of
// smoke turned to the camera, let go of one after another and carried by the air. Drawn on the card (RpSmokeGpu.cs).
public sealed partial class Plugin {
    private struct Smoke { public Vector3 At, Go; public float Age, Life, From, To, Thick, Turn, Spin, Own, Stretch, Light, Rise, Drag, Sway, Grow; public int Tile, Hot; }
    private sealed class Smoker { public Vector3 Was; public bool Had; public float Owed, Bubbles, Struck, Lean; public Vector3 Went; public int Seen; public readonly List<(Vector3 At, float Age, float Life, float Size)> Fizz = new(); }

    private readonly List<Smoke> rpSmoke = new();
    private readonly Dictionary<long, Smoker> rpSmokers = new();
    private readonly Dictionary<nint, (SlappyProps.Pose Lips, float Scale)> rpLips = new();
    private readonly Random rpAir = new();
    private readonly SmokePuff[][] rpSmokeSpare = { new SmokePuff[SmokeMost], new SmokePuff[SmokeMost], new SmokePuff[SmokeMost], new SmokePuff[SmokeMost] };
    private int rpSmokeTurn;
    private float rpSmokeTime;
    private SmokeFrame? smokeFrame;
    private SmokeFrame? SmokeNow => Volatile.Read(ref smokeFrame);

    private bool RpSmokeAny => rpSmoke.Count > 0 || rpFlows.Count > 0 || smokeFrame != null;
    private float Air(float from, float to) => from + (to - from) * rpAir.NextSingle();

    private void RpSmokeClear() {
        rpSmoke.Clear();
        rpSmokers.Clear();
        rpLips.Clear();
        rpFlows.Clear();
        rpStreams.Clear();
        Volatile.Write(ref smokeFrame, null);
    }

    /// <summary>(The bone update, the props where they are) a moment on.</summary>
    private void RpSmokeStep(PropScene scene) {
        if(!config.RpSmoke && rpSmokers.Count > 0) RpSmokeClear();   // (a pour's no smoke: that stays)
        var dt = Math.Clamp(lastDt, 0, .1f);
        rpSmokeTime = (rpSmokeTime + dt) % 3600;
        RpSmokeAge(rpSmoke, dt, rpSmokeTime);
        RpPourStep(scene, dt);
        if(config.RpSmoke) foreach(var item in rpItems.Values) {
            var p = item.P;
            if(!p.Lit && !p.Fizzy && p.Rig.Kind != "lighter" || !item.Shown) { rpSmokers.Remove(p.Id); continue; }
            if(!rpSmokers.TryGetValue(p.Id, out var from)) rpSmokers[p.Id] = from = new Smoker();
            from.Seen = renderFrame;
            if(p.Lit) {
                var tip = item.DrawnAt + Vector3.Transform((new Vector3(p.Rig.Tip) - p.Rig.Anchor) * p.Size, item.DrawnTurn);
                RpSmoulder(from, tip, p.Size, dt);
            }
            if(p.Fizzy) RpFizz(from, item, dt);
            if(p.Rig.Kind == "lighter") RpBurn(from, item, dt);
        }
        if(config.RpSmoke) foreach(var cue in scene.Faces) if(cue.Exhale > .03f && rpLips.TryGetValue((nint)cue.Actor, out var mouth)) {
            var vape = false;
            foreach(var p in scene.Props.Values) vape |= p.Owner == cue.Actor && p.Busy && p.Rig.Kind == "vape";
            RpBreathe(cue.Actor, mouth.Lips, mouth.Scale, cue.Exhale, vape, dt);
        }
        RpSmokePublish();
    }

    /// <summary>A thin thread off the tip: puff after puff so near one another it's a line, coming apart as it climbs.</summary>
    private void RpSmoulder(Smoker from, Vector3 tip, float size, float dt) {
        if(!from.Had || Vector3.DistanceSquared(from.Was, tip) > 1) { from.Was = tip; from.Had = true; }
        from.Owed += dt * 44;
        var n = (int)from.Owed;
        from.Owed -= n;
        for(var i = 0; i < n && rpSmoke.Count < SmokeMost - 200; i++) {
            var t = (i + 1f) / n;
            var thin = rpAir.Next(4) != 0;
            rpSmoke.Add(new Smoke {
                At = Vector3.Lerp(from.Was, tip, t) + new Vector3(Air(-1, 1), 0, Air(-1, 1)) * .0009f * size, Go = new Vector3(Air(-.004f, .004f), Air(.066f, .076f), Air(-.004f, .004f)),
                Age = (1 - t) * dt, Life = Air(3.6f, 5.6f), From = .0034f * size, To = Air(.040f, .080f) * size, Thick = thin ? .80f : .85f, Grow = 1.7f, Turn = Air(-.35f, .35f), Spin = Air(-.12f, .12f),
                Own = Air(0, 60), Stretch = Air(1.5f, 2.1f), Light = Air(.95f, 1.08f), Rise = .012f, Drag = .16f, Sway = .034f, Tile = thin ? 12 + rpAir.Next(3) : 8 + rpAir.Next(4),
            });
        }
        from.Was = tip;
    }

    /// <summary>A lighter: sparks as it's struck, and how the flame's leaning.</summary>
    private void RpBurn(Smoker from, RpItem item, float dt) {
        var p = item.P;
        var wick = item.DrawnAt + Vector3.Transform((new Vector3(p.Rig.Tip) - p.Rig.Anchor) * p.Size, item.DrawnTurn);
        if(from.Had && dt > 0) from.Went = Vector3.Lerp(from.Went, (wick - from.Was) / dt, 1 - MathF.Exp(-dt * 9));
        if(from.Went.Length() > 3 || !float.IsFinite(from.Went.LengthSquared())) from.Went = Vector3.Zero;
        (from.Was, from.Had) = (wick, true);
        if(p.Action > .45f && from.Struck <= .45f) {
            var out_ = Vector3.Transform(Vector3.UnitX, item.DrawnTurn);
            for(var i = 0; i < 16 && rpSmoke.Count < SmokeMost; i++)
                rpSmoke.Add(new Smoke { At = wick - out_ * (.009f * p.Size), Go = out_ * Air(.10f, .75f) + new Vector3(Air(-.35f, .35f), Air(.05f, .75f), Air(-.35f, .35f)), Life = Air(.07f, .24f), From = Air(.0007f, .0013f) * p.Size, To = .0004f * p.Size,
                    Thick = 1, Grow = 1, Stretch = 1, Light = 1, Rise = -3.5f, Drag = 2, Hot = 3 });
        }
        from.Struck = p.Action;
    }

    private readonly Dictionary<long, float> rpBreath = new();

    /// <summary>Blown out: a narrow jet from the lips, slowed by the air, billowing out and hanging there.</summary>
    private void RpBreathe(long who, SlappyProps.Pose lips, float scale, float strength, bool vape, float dt) {
        var owed = rpBreath.GetValueOrDefault(who) + dt * strength * (vape ? 62 : 46);
        var n = (int)owed;
        rpBreath[who] = owed - n;
        var ahead = lips.Axis(Vector3.UnitZ);
        Vector3 side = lips.Axis(Vector3.UnitX), up = lips.Axis(Vector3.UnitY);
        for(var i = 0; i < n && rpSmoke.Count < SmokeMost; i++) {
            var speed = Air(.34f, .60f) * (.5f + .5f * strength) * (vape ? 1.05f : 1);
            var way = ahead + side * Air(-.17f, .17f) + up * Air(-.16f, .12f);
            var early = Air(0, dt);
            rpSmoke.Add(new Smoke {
                At = lips.At + (ahead * .012f + side * Air(-.006f, .006f)) * scale + way * speed * early, Go = way * speed * scale, Age = early, Life = vape ? Air(3.6f, 6.2f) : Air(2.7f, 4.6f),
                From = Air(.010f, .016f) * scale, To = (vape ? Air(.24f, .42f) : Air(.15f, .27f)) * scale, Thick = (vape ? .36f : .27f) * Air(.35f, 1.5f), Grow = .72f, Turn = Air(0, MathF.Tau), Spin = Air(-.24f, .24f),
                Own = Air(0, 60), Stretch = Air(.85f, 1.15f), Light = Air(.94f, 1.08f), Rise = .016f, Drag = Air(1.2f, 1.8f), Sway = .034f, Tile = rpAir.Next(4) == 0 ? 12 + rpAir.Next(3) : rpAir.Next(8),
            });
        }
    }

    /// <summary>Every puff a moment on: carried up, slowed, swayed by the same air as those by it, grown, gone.</summary>
    private static void RpSmokeAge(List<Smoke> all, float dt, float time) {
        var kept = 0;
        var drags = dt;
        for(var i = 0; i < all.Count; i++) {
            var s = all[i];
            s.Age += dt;
            if(s.Age >= s.Life || !float.IsFinite(s.At.LengthSquared())) continue;
            var a = s.At;
            var up = Math.Clamp(s.Age * .9f - .1f, 0, 1);   // (a thread's straight at first)
            var air = new Vector3(MathF.Sin(a.Y * 17 - time * 1.1f + a.Z * 3) + .7f * MathF.Sin(a.Y * 37 - time * 1.8f + s.Own * .012f), .35f * MathF.Sin(a.X * 9 + time * .6f),
                MathF.Cos(a.Y * 14 - time * .9f + a.X * 3) + .7f * MathF.Cos(a.Y * 33 - time * 1.6f + s.Own * .012f));
            s.Go = s.Go * MathF.Exp(-s.Drag * drags) + (air * (s.Sway * up) + Vector3.UnitY * s.Rise) * dt;
            s.At += s.Go * dt;
            s.Turn += s.Spin * dt;
            all[kept++] = s;
        }
        all.RemoveRange(kept, all.Count - kept);
    }

    /// <summary>How big and how thick a puff is at its age.</summary>
    private static (float Size, float Thick) RpPuffAt(in Smoke s) {
        var t = Math.Clamp(s.Age / s.Life, 0, 1);
        var size = s.From + (s.To - s.From) * MathF.Pow(t, s.Grow);
        var there = Math.Clamp(s.Age / .07f, 0, 1) * MathF.Pow(1 - t, 1.25f) * (1 - .45f * t);
        return (size, s.Thick * there);
    }

    /// <summary>Bubbles up the inside of a glass, near its side.</summary>
    private void RpFizz(Smoker from, RpItem item, float dt) {
        var p = item.P;
        var fizz = from.Fizz;
        var top = p.Rig.Surface(p.Fill).z;
        var drink = item.Drink;
        var floor = p.Rig.Bands.Length > 0 ? p.Rig.Bands[0][0] : 0;
        for(var i = fizz.Count - 1; i >= 0; i--) {
            var b = fizz[i];
            b.Age += dt;
            b.At.Z += dt * (.030f + b.Size * 14);
            if(b.Age > b.Life || b.At.Z > (drink?.TopAt(MathF.Atan2(b.At.Y, b.At.X)) ?? top) - .001f) fizz.RemoveAt(i); else fizz[i] = b;
        }
        if(p.Fill <= .02f) return;
        from.Bubbles += dt * 34;
        for(; from.Bubbles >= 1; from.Bubbles--) {
            if(fizz.Count > 130) continue;
            var a = Air(0, MathF.Tau);
            var z = floor + (top - floor) * MathF.Pow(rpAir.NextSingle(), 1.8f) * .8f;
            var r = p.Rig.Surface(1).r + .0012f + p.Rig.Shell + .0004f;
            fizz.Add((new Vector3(MathF.Cos(a) * r, MathF.Sin(a) * r, z), 0, 6, Air(.0006f, .0015f)));
        }
    }

    /// <summary>All of it, the furthest first, to be drawn.</summary>
    private void RpSmokePublish() {
        var fizz = 0;
        foreach(var from in rpSmokers.Values) fizz += from.Fizz.Count;
        var alight = false;
        if(config.RpSmoke) foreach(var item in rpItems.Values) alight |= item.Shown && (item.P.Flame > .01f || item.P.Lit);
        if(rpSmoke.Count == 0 && rpStreams.Count == 0 && fizz == 0 && !alight || !CameraPosition(out var camera)) { if(smokeFrame != null) Volatile.Write(ref smokeFrame, null); return; }
        var now = Environment.TickCount64;
        if(!GhostHostReady(now)) return;
        var puffs = rpSmokeSpare[rpSmokeTurn = (rpSmokeTurn + 1) % rpSmokeSpare.Length];
        var anchor = rpSmoke.Count > 0 ? rpSmoke[0].At : rpStreams.Count > 0 ? rpStreams[0].At : camera;
        var n = 0;
        foreach(var stream in rpStreams) puffs[n++] = stream with { At = stream.At - anchor };
        foreach(var item in rpItems.Values) if(rpSmokers.TryGetValue(item.P.Id, out var from)) foreach(var b in from.Fizz) {
            if(n >= SmokeMost) break;
            var at = item.DrawnAt + Vector3.Transform((b.At - item.P.Rig.Anchor) * item.P.Size, item.DrawnTurn);
            if(n == 0 && rpSmoke.Count == 0) anchor = at;
            puffs[n++] = new SmokePuff { At = at - anchor, Size = b.Size * item.P.Size, Thick = .9f * Math.Clamp(b.Age * 8, 0, 1), Tile = 15, Stretch = 1, Light = 1.25f };
        }
        // (a flame, the light off it - and a cigarette's end, brighter on a drag)
        if(alight) foreach(var item in rpItems.Values) {
            var p = item.P;
            if(!item.Shown || n > SmokeMost - 3 || p.Flame <= .01f && !p.Lit) continue;
            var tip = item.DrawnAt + Vector3.Transform((new Vector3(p.Rig.Tip) - p.Rig.Anchor) * p.Size, item.DrawnTurn);
            if(n == 0 && rpSmoke.Count == 0) anchor = tip;
            var view = SafeNormal(camera - tip, Vector3.UnitZ);
            if(p.Flame > .01f) {
                var went = rpSmokers.TryGetValue(p.Id, out var burns) ? burns.Went : Vector3.Zero;
                var across = SafeNormal(Vector3.Cross(Vector3.UnitY, view), Vector3.UnitX);
                var flicker = 1 + .09f * MathF.Sin(rpSmokeTime * 23) + .07f * MathF.Sin(rpSmokeTime * 41 + 1);
                puffs[n++] = new SmokePuff { At = tip - anchor, Size = .0165f * p.Size * (.55f + .45f * p.Flame) * (1 + .04f * MathF.Sin(rpSmokeTime * 17)), Thick = p.Flame, Turn = Math.Clamp(-1.6f * Vector3.Dot(went, across), -.9f, .9f), Own = p.Id % 50, Stretch = 1, Light = 1, Hot = 1 };
                puffs[n++] = new SmokePuff { At = tip + Vector3.UnitY * (.018f * p.Size) + view * .012f - anchor, Size = .135f * p.Size, Thick = .50f * p.Flame * flicker, Stretch = 1, Light = 1, Hot = 2 };
            }
            if(p.Lit) puffs[n++] = new SmokePuff { At = tip + view * (.004f * p.Size) - anchor, Size = (.010f + .012f * p.Action) * p.Size, Thick = (.34f + .75f * p.Action) * (1 + .10f * MathF.Sin(rpSmokeTime * 5 + p.Id)), Stretch = 1, Light = 1, Hot = 2 };
        }
        foreach(ref var s in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rpSmoke)) {
            if(n >= SmokeMost) break;
            var (size, thick) = RpPuffAt(s);
            if(thick < .004f) continue;
            puffs[n++] = new SmokePuff { At = s.At - anchor, Size = size, Thick = thick, Turn = s.Turn, Tile = s.Tile, Own = s.Own, Stretch = 1 + (s.Stretch - 1) * MathF.Min(1, s.Age * 2), Light = s.Light, Hot = s.Hot };
        }
        var eye = camera - anchor;
        Array.Sort(puffs, 0, n, Comparer<SmokePuff>.Create((a, b) => Vector3.DistanceSquared(b.At, eye).CompareTo(Vector3.DistanceSquared(a.At, eye))));
        Volatile.Write(ref smokeFrame, n == 0 ? null : new SmokeFrame(puffs, n, anchor, rpSmokeTime, now));
    }
}
