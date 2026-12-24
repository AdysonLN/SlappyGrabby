using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// A drink on its way down - poured, or out of a glass turned over - as old games had it: one flat strip turned to the camera,
// and a few drops where it lands. Drawn with the smoke (RpSmoke.cs).
public sealed partial class Plugin {
    private sealed class Flow { public Vector3 Lip; public float Since, Stopped = -1, Drop, Wide, Owed, Size, Tint; public bool On, Floor; }
    private readonly Dictionary<long, Flow> rpFlows = new();
    private readonly List<SmokePuff> rpStreams = new();   // (where: the world's)

    private const float RpPourLasts = 49 / 30f;           // (as long as the scene's drink flows: EffectCues.Pour)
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

    private void RpPourStep(PropScene scene, float dt) {
        foreach(var flow in rpFlows.Values) flow.On = false;
        foreach(var effect in scene.Effects) {
            if(effect.Key.Channel != "pour" || effect.AgeSeconds >= RpPourLasts || !scene.Props.TryGetValue(effect.Key.Item, out var from)) continue;
            RpFlow(from, effect.Cue.Position, .20f * effect.Cue.Scale, .0056f * effect.Cue.Scale, effect.Cue.Scale, false);
        }
        foreach(var item in rpItems.Values) {
            if(!item.Spilling || !item.Shown) continue;
            var p = item.P;
            var lip = RpLip(p.Rig, item.DrawnAt, item.DrawnTurn, p.Size);
            var ground = Root((nint)p.Owner, out var at, out _, out _) ? at.Y : lip.Y - 1.2f;
            RpFlow(p, lip, Math.Clamp(lip.Y - ground, .05f, 3), Math.Clamp(p.Rig.Inner[^1][1] * .48f, .008f, .020f) * p.Size, p.Size, true);
        }
        RpFlowAge(rpFlows, rpStreams, rpSmoke, dt, rpAir);
    }

    private void RpFlow(Prop from, Vector3 lip, float drop, float wide, float size, bool floor) {
        if(!rpFlows.TryGetValue(from.Id, out var flow) || flow.Stopped >= 0) rpFlows[from.Id] = flow = new Flow();
        (flow.On, flow.Lip, flow.Drop, flow.Wide, flow.Size, flow.Tint, flow.Floor) = (true, lip, drop, wide, size, RpTint(from.Liquid), floor);
    }

    /// <summary>Each a moment on: its front falling, then - let go of - its end after it; drops where it lands.</summary>
    private static void RpFlowAge(Dictionary<long, Flow> flows, List<SmokePuff> streams, List<Smoke> drops, float dt, Random air) {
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
