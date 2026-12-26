using System;
using System.Collections.Generic;
using System.Numerics;
using Aftertouch.Render;
using SlappyProps;

namespace GrabbySlappy;

// A drink on its way down - poured, or out of a glass turned over: bits of it that fall by themselves (RpStream.cs), drawn see-through
// (PictureFrames.cs). Far off, or where that can't be drawn: one flat strip turned to the camera and a few drops, with the smoke (PropSmoke.cs).
internal sealed class PropPours(PropsSeen seen, PropPicture picture, SmokeAir air) {
    /// <summary>Something's on its way down.</summary>
    internal bool Any => strips.Count > 0 || runs.Count > 0;
    /// <summary>Those far off, to be drawn with the smoke (where: the world's).</summary>
    internal readonly List<SmokePuff> Strips = new();

    internal void Clear() {
        strips.Clear();
        runs.Clear();
        Strips.Clear();
        picture.Overlay.Hide(OverlayLayer.Pour);
    }

    private sealed class Strip { public Vector3 Lip; public float Since, Stopped = -1, Drop, Wide, Owed, Size, Tint; public bool On, Floor; }
    private readonly Dictionary<long, Strip> strips = new();

    private const float StripFar = 8;                   // (metres from the camera: further off the old strip does)
    private static float Fallen(float seconds) => seconds <= 0 ? 0 : 4.9f * seconds * seconds + .35f * seconds;

    /// <summary>A colour in one number, as the smoke's shader takes it.</summary>
    private static float Tint(Vector3 linear) {
        static int One(float v) => (int)MathF.Round(MathF.Pow(Math.Clamp(v, 0, 1), 1 / 2.2f) * 255);
        return One(linear.X) << 16 | One(linear.Y) << 8 | One(linear.Z);
    }

    /// <summary>The lowest of a glass's lip, however it's held.</summary>
    private static Vector3 Lip(PropRig rig, Vector3 grip, Quaternion turn, float size) {
        var axis = Vector3.Transform(Vector3.UnitZ, turn);
        var down = -Vector3.UnitY + axis * axis.Y;
        var slant = down.Length();
        var middle = grip + Vector3.Transform((new Vector3(rig.Rim) - rig.Anchor) * size, turn);
        return slant < 1e-3f ? middle : middle + down / slant * (rig.Inner[^1][1] * size * MathF.Min(1, slant * 1.6f));
    }

    /// <summary>One drink's way down, bit by bit.</summary>
    private sealed class Pouring { public RpStream Stream = new(); public Vector3 Lip, Way = -Vector3.UnitY, Middle, Tint, Rim; public float Ml, Wide, Froth, Floor, Over, Across, Open, Cloud, Size = 1, Time; public bool On; }
    private readonly Dictionary<long, Pouring> runs = new();
    private readonly List<RpStream.Bit> line = new();
    private readonly LiquidPiece[][] spare = { new LiquidPiece[LiquidMost], new LiquidPiece[LiquidMost], new LiquidPiece[LiquidMost] };
    private int turn;

    /// <summary>All that's poured or spilt, a moment on.</summary>
    internal void Step(PropScene scene, float dt) {
        foreach(var flow in strips.Values) flow.On = false;
        foreach(var run in runs.Values) (run.On, run.Ml) = (false, 0);
        CameraPosition(out var camera);
        foreach(var pour in scene.Pours) {
            if(!seen.Items.TryGetValue(pour.From, out var from) || !seen.Items.TryGetValue(pour.To, out var into) || !from.Shown || !into.Shown) continue;
            var p = from.P;
            var lip = p.Rig.Spout.Length == 3 ? PropsSeen.On(from, new Vector3(p.Rig.Spout)) : p.Rig.Cap.Length > 0 || p.Rig.Inner.Length == 0 ? PropsSeen.On(from, p.Rig.Kind == "shaker" ? new Vector3(0, 0, .218f) : new Vector3(p.Rig.Rim)) : Lip(p.Rig, from.DrawnAt, from.DrawnTurn, p.Size);
            var glass = into.P;
            var middle = PropsSeen.On(into, new Vector3(0, 0, glass.Rig.Surface(Math.Max(glass.Fill, .01f)).z));
            if(picture.ScreenRests() || Vector3.Distance(camera, lip) > StripFar) { Far(p, lip, Math.Clamp(lip.Y - middle.Y, .02f, .6f), .0056f * glass.Size, glass.Size, false); continue; }
            var ground = Root((nint)glass.Owner, out var at, out _, out _) ? at.Y : middle.Y - 1.1f;
            Run(p, lip, from.DrawnTurn, pour.Rate, PropScene.LipWide(p.Rig) * p.Size, middle, glass.Rig.Surface(Math.Max(glass.Fill, .01f)).r * glass.Size, ground, glass.Size, dt,
                PropsSeen.On(into, new Vector3(glass.Rig.Rim)), glass.Rig.Inner[^1][1] * glass.Size);
        }
        foreach(var item in seen.Items.Values) {
            if(!item.Spilling || !item.Shown) continue;
            var p = item.P;
            var lip = Lip(p.Rig, item.DrawnAt, item.DrawnTurn, p.Size);
            var ground = Root((nint)p.Owner, out var at, out _, out _) ? at.Y : lip.Y - 1.2f;
            if(picture.ScreenRests() || Vector3.Distance(camera, lip) > StripFar) { Far(p, lip, Math.Clamp(lip.Y - ground, .05f, 3), Math.Clamp(p.Rig.Inner[^1][1] * .48f, .008f, .020f) * p.Size, p.Size, true); continue; }
            Run(p, lip, item.DrawnTurn, 170, PropScene.LipWide(p.Rig) * p.Size, lip with { Y = ground }, .09f, ground, p.Size, dt);
        }
        foreach(var (id, run) in runs) {
            run.Time += dt;
            // (in through the glass's mouth; past it, on down)
            run.Stream.Step(dt, run.Lip, run.Way, run.Ml, run.Wide, new RpStream.Vessel(run.Rim, run.Open, run.Middle.Y, run.Across, run.Floor), run.Froth, air.Chance);
            run.Over = run.On || run.Stream.Count > 0 || run.Stream.Drops.Length > 0 ? 0 : run.Over + dt;
            if(run.Over > 1.2f) runs.Remove(id);
        }
        Fall(dt);
        Draw();
    }

    private void Run(Prop from, Vector3 lip, Quaternion turn, float ml, float wide, Vector3 middle, float across, float floor, float size, float dt, Vector3 rim = default, float open = 0) {
        if(!runs.TryGetValue(from.Id, out var run)) { if(runs.Count > 8) return; runs[from.Id] = run = new Pouring(); }
        var way = PropScene.PourWay(turn);
        run.Way = run.On || run.Over > 0 || run.Stream.Count == 0 ? way : SafeNormal(Vector3.Lerp(run.Way, way, 1 - MathF.Exp(-dt * 14)), way);
        (run.On, run.Lip, run.Ml, run.Wide, run.Tint, run.Middle, run.Across, run.Floor, run.Size) = (true, lip, ml, wide, Vector3.Clamp(RpShown(from.Liquid), Vector3.Zero, Vector3.One), middle, across, floor, size);
        // (milk's white all through, however thin it runs: a stream of it was as clear as water)
        (run.Rim, run.Open, run.Cloud) = (rim, open, RpRecipes.Clouds(from.Inside));
        run.Froth = from.Fizzy || from.Inside.Fizz > .4f || from.Type is "rp_champagne" or "rp_can_cola" or "rp_can_citrus" or "rp_can_energy" ? .6f : .10f;
    }

    /// <summary>All of them as the card takes them: where they land, their pieces, their drops.</summary>
    private void Draw() {
        if(runs.Count == 0 || picture.ScreenRests()) { picture.Overlay.Hide(OverlayLayer.Pour); return; }
        var now = Environment.TickCount64;
        if(!picture.GhostHostReady(now, PictureFor.Effect)) return;
        var to = spare[turn = (turn + 1) % spare.Length];
        var n = 0;
        Vector3? anchor = null;
        foreach(var run in runs.Values) {
            var from = anchor ??= run.Lip;
            var stream = run.Stream;
            if(stream.Lands.Hard > .02f || stream.Lands.Froth > .02f)
                to[n++] = LiquidPiece.Landing(stream.Lands.At + Vector3.UnitY * .0005f - from, MathF.Min(run.Across * .97f, .05f * run.Size), stream.Lands.Hard * .8f, stream.Lands.Froth, run.Tint, run.Cloud);
            stream.Line(line, run.Lip, run.Way, run.Ml, run.Wide, 3);
            for(var i = 1; i < line.Count && n < LiquidMost - 60; i++) {
                var (low, high) = (line[i - 1], line[i]);
                if(!high.Joined) continue;
                if(Vector3.DistanceSquared(low.At, high.At) < 1e-9f) continue;
                to[n++] = LiquidPiece.Stream(high.At - from, low.At - from, high.R, low.R, high.Age, low.Age, high.Born, run.Tint, run.Cloud);
            }
            foreach(var drop in stream.Drops) { if(n >= LiquidMost) break; to[n++] = LiquidPiece.Drop(drop.At - from, drop.R, run.Tint, run.Cloud); }
        }
        if(n == 0) picture.Overlay.Hide(OverlayLayer.Pour); else picture.Overlay.Show(OverlayLayer.Pour, new PourFrame(to, n, anchor!.Value, air.Time, now, OverlayView()));
    }

    private void Far(Prop from, Vector3 lip, float drop, float wide, float size, bool floor) {
        if(!strips.TryGetValue(from.Id, out var flow) || flow.Stopped >= 0) strips[from.Id] = flow = new Strip();
        (flow.On, flow.Lip, flow.Drop, flow.Wide, flow.Size, flow.Tint, flow.Floor) = (true, lip, drop, wide, size, Tint(from.Liquid), floor);
    }

    /// <summary>Each a moment on: its front falling, then - let go of - its end after it; drops where it lands.</summary>
    private void Fall(float dt) {
        Strips.Clear();
        foreach(var (id, flow) in strips) {
            flow.Since += dt;
            if(!flow.On) flow.Stopped = MathF.Max(0, flow.Stopped) + dt;
            float front = MathF.Min(Fallen(flow.Since), flow.Drop), end = Fallen(flow.Stopped);
            if(end >= flow.Drop || !float.IsFinite(flow.Lip.LengthSquared())) { strips.Remove(id); continue; }
            if(front - end > .001f && Strips.Count < 40)
                Strips.Add(new SmokePuff { At = flow.Lip - Vector3.UnitY * end, Size = flow.Wide, Thick = 1, Turn = front - end, Tile = end, Own = flow.Tint, Stretch = 1, Light = 1, Hot = 4 });
            if(front < flow.Drop) continue;
            var lands = flow.Lip - Vector3.UnitY * (flow.Drop - .003f);
            for(flow.Owed += dt * (flow.Floor ? 110 : 60); flow.Owed >= 1; flow.Owed--) {
                if(!air.Room(200)) continue;
                var (s, c) = MathF.SinCos(air.Some(0, MathF.Tau));
                var hard = flow.Floor ? 1f : .34f;
                air.Add(new SmokeAir.Puff { At = lands + new Vector3(c, 0, s) * (flow.Wide * .5f), Go = new Vector3(c * air.Some(.1f, .75f), air.Some(.7f, 1.9f), s * air.Some(.1f, .75f)) * hard * flow.Size, Life = flow.Floor ? air.Some(.18f, .36f) : air.Some(.10f, .17f),
                    From = air.Some(.0016f, .0036f) * (flow.Floor ? 1.7f : .75f) * flow.Size, To = .001f * flow.Size, Thick = 1.6f, Grow = 1, Stretch = 1, Light = 1, Rise = -9.8f, Own = flow.Tint, Hot = 5 });
            }
        }
    }
}
