using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using SlappyProps;

namespace GrabbySlappy;

// A drink on its way down - poured, or out of a glass turned over: bits of it that fall by themselves (RpStream.cs), drawn see-through
// (RpScreen.cs). Far off, or where that can't be drawn: one flat strip turned to the camera and a few drops, with the smoke (RpSmoke.cs).
public sealed partial class Plugin {
    private sealed class Strip { public Vector3 Lip; public float Since, Stopped = -1, Drop, Wide, Owed, Size, Tint; public bool On, Floor; }
    private readonly Dictionary<long, Strip> rpFlows = new();
    private readonly List<SmokePuff> rpStreams = new();   // (where: the world's)

    private const float RpStripFar = 8;                   // (metres from the camera: further off the old strip does)
    private static float RpFallen(float seconds) => seconds <= 0 ? 0 : 4.9f * seconds * seconds + .35f * seconds;

    /// <summary>A colour in one number, as the shader takes it.</summary>
    private static float RpTint(Vector3 linear) {
        static int One(float v) => (int)MathF.Round(MathF.Pow(Math.Clamp(v, 0, 1), 1 / 2.2f) * 255);
        return One(linear.X) << 16 | One(linear.Y) << 8 | One(linear.Z);
    }

    /// <summary>The lowest of a glass's lip, however it's held.</summary>
    private static Vector3 RpLip(PropRig rig, Vector3 grip, Quaternion turn, float size) {
        var axis = Vector3.Transform(Vector3.UnitZ, turn);
        var down = -Vector3.UnitY + axis * axis.Y;
        var slant = down.Length();
        var middle = grip + Vector3.Transform((new Vector3(rig.Rim) - rig.Anchor) * size, turn);
        return slant < 1e-3f ? middle : middle + down / slant * (rig.Inner[^1][1] * size * MathF.Min(1, slant * 1.6f));
    }

    /// <summary>One drink's way down, bit by bit.</summary>
    private sealed class Pouring { public RpStream Stream = new(); public Vector3 Lip, Way = -Vector3.UnitY, Middle; public float Ml, Wide, Tint, Froth, Floor, Over, Across, Size = 1, Time; public bool On; }
    private readonly Dictionary<long, Pouring> rpRuns = new();
    private readonly List<RpStream.Bit> rpLine = new();
    private readonly SmokePuff[][] rpBits = { new SmokePuff[LiquidMost], new SmokePuff[LiquidMost], new SmokePuff[LiquidMost] };
    private int rpBitsTurn;

    private void RpPourStep(PropScene scene, float dt) {
        foreach(var flow in rpFlows.Values) flow.On = false;
        foreach(var run in rpRuns.Values) (run.On, run.Ml) = (false, 0);
        CameraPosition(out var camera);
        foreach(var pour in scene.Pours) {
            if(!rpItems.TryGetValue(pour.From, out var from) || !rpItems.TryGetValue(pour.To, out var into) || !from.Shown || !into.Shown) continue;
            var p = from.P;
            var lip = p.Rig.Cap.Length > 0 || p.Rig.Inner.Length == 0 ? from.DrawnAt + Vector3.Transform((new Vector3(p.Rig.Kind == "shaker" ? new[] { 0, 0, .218f } : p.Rig.Rim) - p.Rig.Anchor) * p.Size, from.DrawnTurn) : RpLip(p.Rig, from.DrawnAt, from.DrawnTurn, p.Size);
            var glass = into.P;
            var middle = into.DrawnAt + Vector3.Transform((new Vector3(0, 0, glass.Rig.Surface(Math.Max(glass.Fill, .01f)).z) - glass.Rig.Anchor) * glass.Size, into.DrawnTurn);
            if(rpScreenBroken || Vector3.Distance(camera, lip) > RpStripFar) { RpStrip(p, lip, Math.Clamp(lip.Y - middle.Y, .02f, .6f), .0056f * glass.Size, glass.Size, false); continue; }
            var ground = Root((nint)glass.Owner, out var at, out _, out _) ? at.Y : middle.Y - 1.1f;
            RpRun(p, lip, from.DrawnTurn, pour.Rate, PropScene.LipWide(p.Rig) * p.Size, middle, glass.Rig.Surface(Math.Max(glass.Fill, .01f)).r * glass.Size, ground, glass.Size, dt);
        }
        foreach(var item in rpItems.Values) {
            if(!item.Spilling || !item.Shown) continue;
            var p = item.P;
            var lip = RpLip(p.Rig, item.DrawnAt, item.DrawnTurn, p.Size);
            var ground = Root((nint)p.Owner, out var at, out _, out _) ? at.Y : lip.Y - 1.2f;
            if(rpScreenBroken || Vector3.Distance(camera, lip) > RpStripFar) { RpStrip(p, lip, Math.Clamp(lip.Y - ground, .05f, 3), Math.Clamp(p.Rig.Inner[^1][1] * .48f, .008f, .020f) * p.Size, p.Size, true); continue; }
            RpRun(p, lip, item.DrawnTurn, 170, PropScene.LipWide(p.Rig) * p.Size, lip with { Y = ground }, .09f, ground, p.Size, dt);
        }
        List<long>? done = null;
        foreach(var (id, run) in rpRuns) {
            run.Time += dt;
            // (into the glass where it's over that; past it, on down)
            run.Stream.Step(dt, run.Lip, run.Way, run.Ml, run.Wide, at => new Vector2(at.X - run.Middle.X, at.Z - run.Middle.Z).Length() < run.Across * 1.25f ? run.Middle.Y : run.Floor, run.Froth, rpAir);
            run.Over = run.On || run.Stream.Count > 0 || run.Stream.Drops.Length > 0 ? 0 : run.Over + dt;
            if(run.Over > 1.2f) (done ??= new()).Add(id);
        }
        if(done != null) foreach(var id in done) rpRuns.Remove(id);
        RpStripAge(rpFlows, rpStreams, rpSmoke, dt, rpAir);
        RpRunsPublish();
    }

    private void RpRun(Prop from, Vector3 lip, Quaternion turn, float ml, float wide, Vector3 middle, float across, float floor, float size, float dt) {
        if(!rpRuns.TryGetValue(from.Id, out var run)) { if(rpRuns.Count > 8) return; rpRuns[from.Id] = run = new Pouring(); }
        var way = PropScene.PourWay(turn);
        run.Way = run.On || run.Over > 0 || run.Stream.Count == 0 ? way : SafeNormal(Vector3.Lerp(run.Way, way, 1 - MathF.Exp(-dt * 14)), way);
        (run.On, run.Lip, run.Ml, run.Wide, run.Tint, run.Middle, run.Across, run.Floor, run.Size) = (true, lip, ml, wide, RpTint(from.Liquid), middle, across, floor, size);
        run.Froth = from.Fizzy || from.Type is "rp_champagne" or "rp_can_cola" or "rp_can_citrus" or "rp_can_energy" ? .6f : .10f;
    }

    /// <summary>All of them as the card takes them (RpShaders/Liquid.hlsl): where they land, their pieces, their drops.</summary>
    private void RpRunsPublish() {
        if(rpRuns.Count == 0 || rpScreenBroken) { if(liquidFrame != null) Volatile.Write(ref liquidFrame, null); return; }
        var now = Environment.TickCount64;
        if(!GhostHostReady(now)) return;
        var to = rpBits[rpBitsTurn = (rpBitsTurn + 1) % rpBits.Length];
        var n = 0;
        Vector3? anchor = null;
        foreach(var run in rpRuns.Values) {
            var from = anchor ??= run.Lip;
            var stream = run.Stream;
            if(stream.Lands.Hard > .02f || stream.Lands.Froth > .02f)
                to[n++] = new SmokePuff { At = stream.Lands.At + Vector3.UnitY * .0005f - from, Size = MathF.Min(run.Across * .97f, .05f * run.Size), Thick = stream.Lands.Hard * .8f, Turn = stream.Lands.Froth, Own = run.Tint, Stretch = 0, Hot = 8 };
            stream.Line(rpLine, run.Lip, run.Way, run.Ml, run.Wide, 3);
            for(var i = 1; i < rpLine.Count && n < LiquidMost - 60; i++) {
                var (low, high) = (rpLine[i - 1], rpLine[i]);
                if(!high.Joined) continue;
                var down = low.At - high.At;
                if(down.LengthSquared() < 1e-9f) continue;
                to[n++] = new SmokePuff { At = high.At - from, Size = high.R, Thick = low.R, Turn = down.X, Tile = down.Y, Own = run.Tint, Stretch = down.Z,
                    Light = MathF.Round(MathF.Max(0, high.Age) * 1000) + Math.Clamp(low.Age - high.Age, 0, .99f), Hot = 6, Spare = high.Born };
            }
            foreach(var drop in stream.Drops) { if(n >= LiquidMost) break; to[n++] = new SmokePuff { At = drop.At - from, Size = drop.R, Own = run.Tint, Hot = 7 }; }
        }
        Volatile.Write(ref liquidFrame, n == 0 ? null : new LiquidFrame(to, n, anchor!.Value, rpSmokeTime, now, SmokeView()));
    }

    private void RpStrip(Prop from, Vector3 lip, float drop, float wide, float size, bool floor) {
        if(!rpFlows.TryGetValue(from.Id, out var flow) || flow.Stopped >= 0) rpFlows[from.Id] = flow = new Strip();
        (flow.On, flow.Lip, flow.Drop, flow.Wide, flow.Size, flow.Tint, flow.Floor) = (true, lip, drop, wide, size, RpTint(from.Liquid), floor);
    }

    /// <summary>Each a moment on: its front falling, then - let go of - its end after it; drops where it lands.</summary>
    private static void RpStripAge(Dictionary<long, Strip> flows, List<SmokePuff> streams, List<Smoke> drops, float dt, Random air) {
        float Air(float from, float to) => from + (to - from) * air.NextSingle();
        streams.Clear();
        List<long>? done = null;
        foreach(var (id, flow) in flows) {
            flow.Since += dt;
            if(!flow.On) flow.Stopped = MathF.Max(0, flow.Stopped) + dt;
            float front = MathF.Min(RpFallen(flow.Since), flow.Drop), end = RpFallen(flow.Stopped);
            if(end >= flow.Drop || !float.IsFinite(flow.Lip.LengthSquared())) { (done ??= new()).Add(id); continue; }
            if(front - end > .001f && streams.Count < 40)
                streams.Add(new SmokePuff { At = flow.Lip - Vector3.UnitY * end, Size = flow.Wide, Thick = 1, Turn = front - end, Tile = end, Own = flow.Tint, Stretch = 1, Light = 1, Hot = 4 });
            if(front < flow.Drop) continue;
            var lands = flow.Lip - Vector3.UnitY * (flow.Drop - .003f);
            for(flow.Owed += dt * (flow.Floor ? 110 : 60); flow.Owed >= 1; flow.Owed--) {
                if(drops.Count >= SmokeMost - 200) continue;
                var (s, c) = MathF.SinCos(Air(0, MathF.Tau));
                var hard = flow.Floor ? 1f : .34f;
                drops.Add(new Smoke { At = lands + new Vector3(c, 0, s) * (flow.Wide * .5f), Go = new Vector3(c * Air(.1f, .75f), Air(.7f, 1.9f), s * Air(.1f, .75f)) * hard * flow.Size, Life = flow.Floor ? Air(.18f, .36f) : Air(.10f, .17f),
                    From = Air(.0016f, .0036f) * (flow.Floor ? 1.7f : .75f) * flow.Size, To = .001f * flow.Size, Thick = 1.6f, Grow = 1, Stretch = 1, Light = 1, Rise = -9.8f, Own = flow.Tint, Hot = 5 });
            }
        }
        if(done != null) foreach(var id in done) flows.Remove(id);
    }
}
