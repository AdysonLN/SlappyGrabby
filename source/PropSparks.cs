using System;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// Ash knocked off a cigarette: flakes of it coming down, a few sparks that go out on the way, a breath of dust. (The end of it that breaks off
// in one piece: the model's own.) Everybody sees it by themselves, off the tap they've been told of. And the glitter of something breaking, the
// sparks of a butt that's flicked away.
internal sealed class PropSparks(PropsSeen seen, SmokeAir air, Func<bool> smokes) {
    /// <summary>So much of it (0 to 1), off its end as it is now.</summary>
    internal void AshFalls(Prop p, float much) {
        if(!smokes() || !seen.Items.TryGetValue(p.Id, out var item) || !item.Shown || seen.Unseen((nint)p.Owner)) return;
        var size = p.Size * (p.Rig.Thick > .007f ? 1.5f : 1);
        var at = PropsSeen.On(item, PropScene.TipOf(p));
        var share = SmokeFit.Share(at);
        if(share <= 0) return;
        // (how far down: into the tray it's over, or the ground)
        var floor = seen.Under(item, at);
        foreach(var tray in seen.Items.Values) {
            if(tray.P.Rig.Kind != "ashtray" || !tray.Shown) continue;
            var off = at - tray.DrawnAt;
            if(new Vector2(off.X, off.Z).Length() < .07f * tray.P.Size && off.Y is > -.02f and < .30f) floor = MathF.Max(floor, tray.DrawnAt.Y + (tray.P.Rig.Floor - tray.P.Rig.Anchor.Z) * tray.P.Size);
        }
        var down = Math.Clamp(at.Y - floor, .01f, 2);
        // (as light as it is it's soon as fast as it gets)
        const float pull = 5.5f, drag = 3.4f;
        float Takes(float far, float go) { float t = 0, v = go, y = 0; for(; t < 2 && y < far; t += .02f) { v += (pull - v * drag) * .02f; y += v * .02f; } return t; }
        var flakes = (int)MathF.Round((5 + 13 * Math.Clamp(much, 0, 1)) * MathF.Min(1, share));
        for(var i = 0; i < flakes && air.Room(40); i++) {
            Vector3 from = at + new Vector3(air.Some(-1, 1), air.Some(-.6f, .6f), air.Some(-1, 1)) * (.0032f * size), go = new(air.Some(-.09f, .09f), air.Some(-.22f, .06f), air.Some(-.09f, .09f));
            var takes = Takes(down, -go.Y);
            var wide = air.Some(.0006f, .0016f) * size;
            var light = air.Some(.42f, .78f);
            // (on till it's there, not fading on the way)
            air.Add(new SmokeAir.Puff { At = from, Go = go, Life = takes * 1.9f, From = wide, To = wide * .9f, Thick = 2.2f, Grow = 1, Turn = air.Some(0, MathF.Tau), Spin = air.Some(-6, 6), Own = air.Some(0, 60), Stretch = air.Some(.7f, 1.5f), Light = light, Rise = -pull, Drag = drag, Sway = .05f, Tile = air.Chance.Next(8) });
            if(i % 3 == 0) {
                var lies = new Vector3(from.X + go.X * (1 - MathF.Exp(-drag * takes)) / drag, floor + .002f, from.Z + go.Z * (1 - MathF.Exp(-drag * takes)) / drag);
                air.Add(new SmokeAir.Puff { At = lies, Age = -takes, Life = air.Some(1.1f, 2.2f), From = wide * 1.1f, To = wide * 1.1f, Thick = 1.8f, Grow = 1, Turn = air.Some(0, MathF.Tau), Own = air.Some(0, 60), Stretch = air.Some(.8f, 1.3f), Light = light, Tile = air.Chance.Next(8) });
            }
        }
        // (a crumb or two still glowing, if it is)
        if(p.Lit) for(var i = 0; i < 2 + (int)(much * 5) && air.Room(40); i++)
            air.Add(new SmokeAir.Puff { At = at, Go = new Vector3(air.Some(-.16f, .16f), air.Some(-.12f, .14f), air.Some(-.16f, .16f)), Life = MathF.Min(air.Some(.16f, .46f), Takes(down, .05f)), From = air.Some(.0005f, .0010f) * size, To = .0003f * size, Thick = 1, Grow = 1, Stretch = 1, Light = 1, Rise = -4.5f, Drag = 2.2f, Hot = 3 });
        // (and what's too fine to fall)
        for(var i = 0; i < 3 && air.Room(40); i++)
            air.Add(new SmokeAir.Puff { At = at, Go = new Vector3(air.Some(-.05f, .05f), air.Some(-.12f, -.03f), air.Some(-.05f, .05f)), Life = air.Some(.5f, .95f), From = .0025f * size, To = air.Some(.010f, .020f) * size, Thick = .10f + .10f * much, Grow = .8f, Turn = air.Some(0, MathF.Tau), Spin = air.Some(-.6f, .6f), Own = air.Some(0, 60), Stretch = 1, Light = air.Some(.7f, .85f), Rise = -.02f, Drag = 2.4f, Sway = .03f, Tile = air.Chance.Next(8) });
    }

    /// <summary>The finest of it: a moment's glitter off where it was hit.</summary>
    internal void Glitter(Vector3 at, Vector3 way, float hard, float size) {
        if(!smokes()) return;
        var many = (int)Math.Clamp(hard * 3, 8, 26);
        for(var i = 0; i < many && air.Room(); i++)
            air.Add(new SmokeAir.Puff { At = at + way * .02f, Go = (way * air.Some(.4f, 1.6f) + new Vector3(air.Some(-1, 1), air.Some(-.2f, 1), air.Some(-1, 1))) * air.Some(.5f, 1.6f), Life = air.Some(.14f, .5f), From = air.Some(.0006f, .0013f) * size, To = .0004f * size,
                Thick = 1, Grow = 1, Stretch = 1, Light = 1, Rise = -5.5f, Drag = 1.2f, Hot = 0 });
    }

    /// <summary>Sparks: a few as it's let go of, a burst of them where it comes down on its lit end's side.</summary>
    internal void Knocks(Prop p, Vector3 at, float speed) {
        if(!smokes() || !p.Lit) return;
        var many = speed <= 0 ? 5 : (int)Math.Clamp(speed * 5, 3, 16);
        var size = p.Size * (p.Rig.Thick > .007f ? 1.6f : 1);
        for(var i = 0; i < many && air.Room(); i++)
            air.Add(new SmokeAir.Puff { At = at, Go = new Vector3(air.Some(-.5f, .5f), speed <= 0 ? air.Some(-.1f, .4f) : air.Some(.15f, .5f) * MathF.Min(1 + speed * .5f, 2.4f), air.Some(-.5f, .5f)), Life = air.Some(.10f, .42f), From = air.Some(.0007f, .0014f) * size, To = .0004f * size,
                Thick = 1, Grow = 1, Stretch = 1, Light = 1, Rise = -4.5f, Drag = 1.6f, Hot = 3 });
    }
}
