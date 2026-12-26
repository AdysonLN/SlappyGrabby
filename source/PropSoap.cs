using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// Soap bubbles in the game: off whoever's blowing them, drawn with the smoke (Aftertouch's Bubble), burst on what's there - a wall, the floor, someone, a hand.
internal sealed partial class PropEffects {
    private readonly SoapBubbles rpSoap = new();
    private bool RpSoapAny => rpSoap.All.Count > 0 || rpSoap.Blowers.Count > 0;
    private static readonly float SoapDrop = Aftertouch.Render.EffectSprite.Colour(new(.86f, .93f, 1));

    /// <summary>(With the smoke, every frame) blown, carried on, burst.</summary>
    private void RpSoapStep(PropScene scene, float dt) {
        if(rpSoap.Blowers.Count > 0) { List<long>? gone = null; foreach(var id in rpSoap.Blowers.Keys) if(!rpItems.TryGetValue(id, out var it) || !it.P.Busy) (gone ??= new()).Add(id); if(gone != null) foreach(var id in gone) rpSoap.Blowers.Remove(id); }
        foreach(var item in rpItems.Values) {
            var p = item.P;
            if(p.Rig.Kind != "bubbles" || !p.Busy || !p.WandOut || !item.Shown || p.Rig.Wand.Length != 4 || !rpLips.TryGetValue((nint)p.Owner, out var mouth)) continue;
            var ring = item.DrawnAt + Vector3.Transform((p.Wand.Apply(new Vector3(0, 0, p.Rig.Wand[0])) - p.Rig.Anchor) * p.Size, item.DrawnTurn);
            rpSoap.Blow(p.Id, ring, SafeNormal(mouth.Lips.Axis(Vector3.UnitZ) + Vector3.UnitY * .10f, Vector3.UnitZ), p.Blows * RpSmokeShare(ring), mouth.Scale, dt, item.From.Length == 0);
        }
        if(rpSoap.All.Count == 0) return;
        rpSoap.Step(dt, rpSmokeTime, RpSoapHits, RpSoapTouched);
        foreach(var (at, r, go) in rpSoap.Burst) {
            // (a sound of its own, once there is one: rp_pop, .15 loud, heard to 5 m)
            for(var i = 0; i < 7 && rpSmoke.Count < SmokeMost - 100; i++) {
                var way = SafeNormal(new Vector3(Air(-1, 1), Air(-1, 1), Air(-1, 1)), Vector3.UnitY);
                rpSmoke.Add(new Smoke { At = at + way * r, Go = go * .4f + way * Air(.10f, .30f), Life = Air(.12f, .26f), From = Air(.0007f, .0014f), To = .0004f, Thick = .8f, Grow = 1, Stretch = 1, Light = 1.1f, Rise = -4, Drag = 4, Hot = 5, Own = SoapDrop });
            }
        }
        rpSoap.Burst.Clear();
    }
    private static bool RpSoapHits(Vector3 from, Vector3 way) { var l = way.Length(); return l > 1e-5f && RpHits(from, way / l, l) != null; }
    /// <summary>Someone there: a body, a hand. Not who blew it, just yet.</summary>
    private bool RpSoapTouched(Vector3 at, float r, float age, long who) {
        long owner = rpItems.TryGetValue(who, out var from) ? from.P.Owner : 0;
        foreach(var (actor, mouth) in rpLips) {
            if(actor == owner && age < .9f || Vector3.DistanceSquared(mouth.Lips.At, at) > 4 || !Root(actor, out var foot, out _, out _)) continue;
            // (their head, what's under it)
            var head = mouth.Lips.At + mouth.Lips.Axis(new Vector3(0, .05f, -.09f)) * mouth.Scale;
            if(Vector3.Distance(head, at) < .125f * mouth.Scale + r) return true;
            var low = foot + Vector3.UnitY * (.15f * mouth.Scale); var line = head - Vector3.UnitY * (.24f * mouth.Scale) - low; var on = low + line * Math.Clamp(Vector3.Dot(at - low, line) / MathF.Max(line.LengthSquared(), .01f), 0, 1);
            if(Vector3.Distance(on, at) < .15f * mouth.Scale + r) return true;
            for(var side = 0; side < 2; side++) if(rpArms.TryGetValue((actor, side), out var arm) && arm.Weight > .3f && Vector3.Distance(arm.WristWorld + arm.FingersWorld * (.09f * mouth.Scale), at) < .055f * mouth.Scale + r) return actor != owner || age > 1.2f;
        }
        return false;
    }
    /// <summary>Every one, to be drawn with the smoke.</summary>
    private int RpSoapDrawn(SmokePuff[] puffs, int n, Vector3 anchor) {
        foreach(ref var b in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rpSoap.All)) {
            if(n >= SmokeMost) return n;
            var (stretch, turn, thin) = SoapBubbles.Look(b, rpSmokeTime);
            puffs[n++] = new SmokePuff { At = b.At - anchor, Size = b.R, Thick = Math.Clamp(b.Age * 12 + .55f, 0, 1), Turn = turn, Tile = thin, Own = b.Own, Stretch = stretch, Light = 1, Hot = 7 };
        }
        foreach(var blower in rpSoap.Blowers.Values) if(n < SmokeMost && SoapBubbles.OnRing(blower) is { } one) puffs[n++] = new SmokePuff { At = one.At - anchor, Size = one.R, Thick = .8f, Own = blower.R * 3000, Stretch = 1, Light = 1, Hot = 7 };
        return n;
    }
}
