using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// Steam off what's hot: a cup of coffee, tea, chocolate - thin curls off the top of it, less and less as it cools (Prop.Heat). A pot's
// comes out of its spout, a paper cup's out of the hole in its lid. With the smoke: the same puffs, the same air.
internal sealed class PropSteam(SmokeAir air) {
    private const float SteamNear = 4, SteamFar = 14;      // (metres from the camera: all of it; none any more)
    private const int SteamMost = 420;                     // (puffs of it at once, everyone's: a full cafe's cups share them)
    /// <summary>The top of one, as it's carried about.</summary>
    private sealed class Cup { public Vector3 Was, Went; public bool Had; public float Owed; }

    private readonly Dictionary<long, Cup> cups = new();   // (by the prop's number)
    private float wants, wanted;                           // (...as many puffs as there'd be: this frame's, the last one's)

    /// <summary>What's kept of those that are no more: let go of.</summary>
    internal void Gone(Dictionary<long, RpItem> items) { foreach(var id in cups.Keys) if(!items.ContainsKey(id)) cups.Remove(id); }
    internal void Clear() => cups.Clear();
    /// <summary>All of them seen to: what they'd have come to is shared out next time.</summary>
    internal void Shared() => (wanted, wants) = (wants, 0);

    /// <summary>How much something steams, 0 to 1.</summary>
    private static float Steams(Prop p) {
        if(p.Heat <= .3f || p.Rig.Kind != "drink" || p.Fill < .03f || p.IceOn && !RpFluffy(p)) return 0;
        var much = Math.Clamp((p.Heat - .3f) / .5f, 0, 1);
        if(p.Rig.Spout.Length == 3) return much * .55f;
        // (cream keeps it in, a lid most of it, froth some)
        return much * ((p.Tops & Top.Lid) != 0 ? .45f : (p.Tops & Top.Cream) != 0 ? .35f : p.Dress.Froth > .003f ? .75f : 1);
    }

    /// <summary>A moment of it.</summary>
    internal void Step(RpItem item, float dt) {
        var p = item.P;
        if(!item.Shown || Steams(p) is var much && much <= 0) { cups.Remove(p.Id); return; }
        if(!cups.TryGetValue(p.Id, out var from)) cups[p.Id] = from = new Cup();
        var narrow = p.Rig.Spout.Length == 3 || (p.Tops & Top.Lid) != 0;
        var (z, r) = p.Rig.Surface(p.Fill);
        var top = narrow ? PropsSeen.On(item, PropScene.LipOf(p.Rig)) : PropsSeen.On(item, new Vector3(0, 0, z + p.Dress.Froth + .002f));
        if(narrow) r = .004f;
        if(!float.IsFinite(top.LengthSquared())) return;
        // (carried about: it goes along a little, and is left behind)
        if(from.Had && dt > 1e-4f) from.Went = Vector3.Lerp(from.Went, (top - from.Was) / dt, 1 - MathF.Exp(-dt * 9));
        if(!(from.Went.Length() < 3)) from.Went = Vector3.Zero;
        var was = from.Had && Vector3.Distance(from.Was, top) < .5f ? from.Was : top;
        (from.Was, from.Had) = (top, true);
        // (on the move: drawn out behind it, that much thinner)
        var fast = MathF.Min(from.Went.Length(), 2.5f);
        var far = CameraPosition(out var camera) ? Vector3.Distance(camera, top) : 0;
        var there = much * Math.Clamp((SteamFar - far) / (SteamFar - SteamNear), 0, 1);
        if(there <= .01f) return;
        // (a wide mug more of them than an espresso cup)
        var rate = 15 * (.6f + .4f * MathF.Min(r / .035f, 1.3f)) * MathF.Sqrt(there);
        wants += rate * 2;
        from.Owed += dt * rate * (1 + 3.5f * fast) * MathF.Min(1, SteamMost / MathF.Max(wanted, 1));
        for(; from.Owed >= 1; from.Owed--) {
            if(!air.Room(300)) { from.Owed = 0; return; }
            var (sin, cos) = MathF.SinCos(air.Some(0, MathF.Tau));
            var out_ = r * .72f * MathF.Sqrt(air.Chance.NextSingle());
            var thin = air.Chance.Next(3) != 0;
            air.Add(new SmokeAir.Puff {
                At = Vector3.Lerp(was, top, air.Chance.NextSingle()) + new Vector3(cos, 0, sin) * (out_ * p.Size), Go = new Vector3(air.Some(-.008f, .008f), air.Some(.045f, .085f), air.Some(-.008f, .008f)) + from.Went * .60f, Life = air.Some(1.3f, 2.7f) / (1 + 1.2f * fast),
                From = (.004f + r * air.Some(.22f, .40f)) * p.Size, To = air.Some(.026f, .052f) * p.Size * (narrow ? .8f : 1), Thick = (thin ? .17f : .11f) * air.Some(.6f, 1.3f) * MathF.Sqrt(there) / (1 + 1.6f * fast), Grow = .8f, Turn = air.Some(-.3f, .3f), Spin = air.Some(-.18f, .18f),
                Own = air.Some(0, 60), Stretch = air.Some(1.6f, 2.5f), Light = air.Some(1.0f, 1.1f), Rise = .020f, Drag = .55f, Sway = .055f, Tile = thin ? 12 + air.Chance.Next(3) : 8 + air.Chance.Next(4),
            });
        }
    }
}
