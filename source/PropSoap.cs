using System;
using System.Numerics;

namespace GrabbySlappy;

// Soap bubbles in the game: off whoever's blowing them, drawn with the smoke (Aftertouch's Bubble), burst on what's there - a wall, the floor, someone, a hand.
internal sealed class PropSoap(PropsSeen seen, SmokeAir air) {
    private readonly SoapBubbles bubbles = new();
    private Func<Vector3, float, float, long, bool>? touched;
    internal bool Any => bubbles.All.Count > 0 || bubbles.Blowers.Count > 0;
    internal void Clear() => bubbles.Clear();
    private static readonly float SoapDrop = Aftertouch.Render.EffectSprite.Colour(new(.86f, .93f, 1));

    /// <summary>(With the smoke, every frame) blown, carried on, burst.</summary>
    internal void Step(float dt) {
        foreach(var id in bubbles.Blowers.Keys) if(!seen.Items.TryGetValue(id, out var it) || !it.P.Busy) bubbles.Blowers.Remove(id);
        foreach(var item in seen.Items.Values) {
            var p = item.P;
            if(p.Rig.Kind != "bubbles" || !p.Busy || !p.WandOut || !item.Shown || p.Rig.Wand.Length != 4 || seen.LipsOf((nint)p.Owner) is not { } mouth) continue;
            var ring = PropsSeen.On(item, p.Wand.Apply(new Vector3(0, 0, p.Rig.Wand[0])));
            bubbles.Blow(p.Id, ring, SafeNormal(mouth.Lips.Axis(Vector3.UnitZ) + Vector3.UnitY * .10f, Vector3.UnitZ), p.Blows * SmokeFit.Share(ring), mouth.Scale, dt, item.From.Length == 0);
        }
        if(bubbles.All.Count == 0) return;
        bubbles.Step(dt, air.Time, Hits, touched ??= Touched);
        foreach(var (at, r, go) in bubbles.Burst) {
            // (a sound of its own, once there is one: rp_pop, .15 loud, heard to 5 m)
            for(var i = 0; i < 7 && air.Room(100); i++) {
                var way = SafeNormal(new Vector3(air.Some(-1, 1), air.Some(-1, 1), air.Some(-1, 1)), Vector3.UnitY);
                air.Add(new SmokeAir.Puff { At = at + way * r, Go = go * .4f + way * air.Some(.10f, .30f), Life = air.Some(.12f, .26f), From = air.Some(.0007f, .0014f), To = .0004f, Thick = .8f, Grow = 1, Stretch = 1, Light = 1.1f, Rise = -4, Drag = 4, Hot = 5, Own = SoapDrop });
            }
        }
        bubbles.Burst.Clear();
    }
    private bool Hits(Vector3 from, Vector3 way) { var l = way.Length(); return l > 1e-5f && seen.Hits(from, way / l, l) != null; }
    /// <summary>Someone there: a body, a hand. Not who blew it, just yet.</summary>
    private bool Touched(Vector3 at, float r, float age, long who) {
        long owner = seen.Items.TryGetValue(who, out var from) ? from.P.Owner : 0;
        foreach(var actor in seen.LipsKnown()) {
            if(seen.LipsOf(actor) is not { } mouth || actor == owner && age < .9f || Vector3.DistanceSquared(mouth.Lips.At, at) > 4 || !Root(actor, out var foot, out _, out _)) continue;
            // (their head, what's under it)
            var head = mouth.Lips.At + mouth.Lips.Axis(new Vector3(0, .05f, -.09f)) * mouth.Scale;
            if(Vector3.Distance(head, at) < .125f * mouth.Scale + r) return true;
            var low = foot + Vector3.UnitY * (.15f * mouth.Scale); var line = head - Vector3.UnitY * (.24f * mouth.Scale) - low; var on = low + line * Math.Clamp(Vector3.Dot(at - low, line) / MathF.Max(line.LengthSquared(), .01f), 0, 1);
            if(Vector3.Distance(on, at) < .15f * mouth.Scale + r) return true;
            for(var side = 0; side < 2; side++) if(seen.Hand(actor, side) is { } hand && Vector3.Distance(hand.Wrist + hand.Fingers * (.09f * mouth.Scale), at) < .055f * mouth.Scale + r) return actor != owner || age > 1.2f;
        }
        return false;
    }
    /// <summary>Every one, to be drawn with the smoke.</summary>
    internal int Drawn(SmokePuff[] puffs, int n, Vector3 anchor) {
        foreach(ref var b in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(bubbles.All)) {
            if(n >= SmokeMost) return n;
            var (stretch, turn, thin) = SoapBubbles.Look(b, air.Time);
            puffs[n++] = new SmokePuff { At = b.At - anchor, Size = b.R, Thick = Math.Clamp(b.Age * 12 + .55f, 0, 1), Turn = turn, Tile = thin, Own = b.Own, Stretch = stretch, Light = 1, Hot = 7 };
        }
        foreach(var blower in bubbles.Blowers.Values) if(n < SmokeMost && SoapBubbles.OnRing(blower) is { } one) puffs[n++] = new SmokePuff { At = one.At - anchor, Size = one.R, Thick = .8f, Own = blower.R * 3000, Stretch = 1, Light = 1, Hot = 7 };
        return n;
    }
}
