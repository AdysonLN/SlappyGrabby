using System;
using System.Collections.Generic;
using System.Numerics;
using Aftertouch.Render;
using SlappyProps;

namespace GrabbySlappy;

// Smoke off a lit cigarette's tip, a drag blown out, a vape's cloud, the bubbles in a fizzy drink, a lighter's flame: what's let go of into the air
// (SmokeAir.cs), and all that's in it drawn. On the card: PictureFrames.cs.
internal sealed class PropSmoke(PropsSeen seen, PropPicture picture, SmokeAir air) {
    /// <summary>What one gives off, as it goes on.</summary>
    private sealed class Smoker { public Vector3 Was, Last; public bool Had; public float Owed, Bubbles, Struck, Fast; public Vector3 Went; public readonly List<(Vector3 At, float Age, float Life, float Size)> Fizz = new(); }

    private readonly Dictionary<long, Smoker> smokers = new();   // (by the prop's number)
    private readonly Dictionary<long, float> breath = new();     // (whose, how much of a puff they still owe)
    private readonly SmokePuff[][] spare = { new SmokePuff[SmokeMost], new SmokePuff[SmokeMost], new SmokePuff[SmokeMost], new SmokePuff[SmokeMost] };
    private int turn;
    private readonly FarFirst farFirst = new();

    /// <summary>What's kept of those that are no more: let go of.</summary>
    internal void Gone() { foreach(var id in smokers.Keys) if(!seen.Props.Has(id)) smokers.Remove(id); }

    internal void Forget(long who) => breath.Remove(who);
    internal void Clear() {
        smokers.Clear();
        breath.Clear();
        picture.Overlay.Hide(OverlayLayer.Smoke);
    }

    /// <summary>What one gives off this moment.</summary>
    internal void Step(RpItem item, float dt) {
        var p = item.P;
        if(!p.Lit && !p.Fizzy && p.Rig.Kind != "lighter" || !item.Shown) { smokers.Remove(p.Id); return; }
        if(!smokers.TryGetValue(p.Id, out var from)) smokers[p.Id] = from = new Smoker();
        // (coals give off next to none, a match none; a cigar's is thicker, off where it's got to)
        if(p.Lit && p.Rig.Kind == "smoke" && !p.Spent) Smoulder(from, PropsSeen.On(item, p.Tip), p.Size * (p.Rig.Thick > .007f ? 1.5f : 1), dt);
        if(p.Fizzy) Fizz(from, item, dt);
        if(p.Rig.Kind == "lighter" && p.Rig.Jet.Length != 3) Burn(from, item, dt);
    }

    /// <summary>What everyone's blowing out this moment.</summary>
    internal void Breaths(PropScene scene, float dt) {
        foreach(var cue in scene.Faces) if(cue.Exhale > .03f && !seen.Unseen((nint)cue.Actor) && seen.LipsOf((nint)cue.Actor) is { } mouth) {
            bool vape = false, joint = false;
            foreach(var p in scene.Props.Values) if(p.Busy && seen.Holder(p) == (nint)cue.Actor) { vape |= p.Rig.Kind is "vape" or "hose" or "bong"; joint |= p.Like == "rp_joint" || p.Rig.Thick > .007f; }
            Breathe(cue.Actor, mouth.Lips, mouth.Scale, cue.Exhale, vape, dt, joint);
        }
    }

    /// <summary>A thin thread off the tip: puff after puff so near one another it's a line, coming apart as it climbs.</summary>
    private void Smoulder(Smoker from, Vector3 tip, float size, float dt) {
        if(!from.Had || Vector3.DistanceSquared(from.Was, tip) > 1) { from.Was = from.Last = tip; from.Had = true; }
        // (someone moving: it's drawn out into one long thread - so many stretches of it that it bends, each as long as from one to the next)
        var fast = dt > 1e-4f ? Vector3.Distance(from.Last, tip) / dt : 0;
        from.Last = tip;
        from.Fast += (fast - from.Fast) * (1 - MathF.Exp(-dt * 8));
        var drawn = Math.Clamp((fast - .10f) / .25f, 0, 1);
        from.Owed += dt * SmokeFit.Share(tip) * MathF.Max(44, MathF.Min(fast / .035f, 170));
        var n = (int)from.Owed;
        from.Owed -= n;
        if(n == 0 && drawn > .5f) (n, from.Owed) = (1, 0);   // (never off the tip)
        // (a stretch ends where the tip was then: laid out round that spot, half of the last one was out in front of the cigarette)
        var each = n > 0 ? (tip - from.Was) / n : Vector3.Zero;
        // (a real one's is a hair of it, hardly there: thin and faint, gone within a hand's breadth or two)
        var wide = (.0015f + .0010f * drawn) * size;
        var long_ = each.Length() * .5f;
        var back = drawn > 0 && long_ > 1e-5f ? each / (long_ * 2) * ((long_ * SmokeAir.StretchOver + wide) * SmokeAir.StretchShare(long_, wide)) : Vector3.Zero;
        for(var i = 0; i < n && air.Room(200); i++) {
            var t = (i + 1f) / n;
            var thin = drawn > .5f || air.Chance.Next(4) != 0;
            air.Add(new SmokeAir.Puff {
                At = Vector3.Lerp(from.Was, tip, t) - back + new Vector3(air.Some(-1, 1), 0, air.Some(-1, 1)) * .0009f * size, Go = new Vector3(air.Some(-.004f, .004f), air.Some(.066f, .076f), air.Some(-.004f, .004f)),
                Age = (1 - t) * dt, Life = air.Some(2.2f, 3.8f) / (1 + .55f * MathF.Min(from.Fast, 4)), Along = drawn > 0 ? (tip - from.Was) * (.5f / n) : Vector3.Zero, From = wide, To = air.Some(.016f, .036f) * size, Thick = (thin ? .15f : .16f) * (1 + .9f * drawn), Grow = 1.7f, Turn = air.Some(-.35f, .35f), Spin = air.Some(-.12f, .12f),
                Own = air.Some(0, 60), Stretch = air.Some(1.5f, 2.1f), Light = air.Some(.95f, 1.08f), Rise = .012f, Drag = .16f, Sway = .034f, Tile = thin ? 12 + air.Chance.Next(3) : 8 + air.Chance.Next(4),
            });
        }
        if(n > 0) from.Was = tip;
    }

    /// <summary>A lighter: sparks as it's struck, and how the flame's leaning.</summary>
    private void Burn(Smoker from, RpItem item, float dt) {
        var p = item.P;
        var wick = PropsSeen.On(item, new Vector3(p.Rig.Tip));
        if(from.Had && dt > 0) from.Went = Vector3.Lerp(from.Went, (wick - from.Was) / dt, 1 - MathF.Exp(-dt * 9));
        if(from.Went.Length() > 3 || !float.IsFinite(from.Went.LengthSquared())) from.Went = Vector3.Zero;
        (from.Was, from.Had) = (wick, true);
        if(p.Action > .45f && from.Struck <= .45f) {
            var out_ = Vector3.Transform(Vector3.UnitX, item.DrawnTurn);
            for(var i = 0; i < 16 && air.Room(); i++)
                air.Add(new SmokeAir.Puff { At = wick - out_ * (.009f * p.Size), Go = out_ * air.Some(.10f, .75f) + new Vector3(air.Some(-.35f, .35f), air.Some(.05f, .75f), air.Some(-.35f, .35f)), Life = air.Some(.07f, .24f), From = air.Some(.0007f, .0013f) * p.Size, To = .0004f * p.Size,
                    Thick = 1, Grow = 1, Stretch = 1, Light = 1, Rise = -3.5f, Drag = 2, Hot = 3 });
        }
        from.Struck = p.Action;
    }

    /// <summary>Blown out: a narrow jet from the lips, slowed by the air, billowing out and hanging there.</summary>
    private void Breathe(long who, SlappyProps.Pose lips, float scale, float strength, bool vape, float dt, bool joint) {
        var owed = breath.GetValueOrDefault(who) + dt * strength * (vape ? 59 : joint ? 49 : 39) * SmokeFit.Share(lips.At);
        var n = (int)owed;
        breath[who] = owed - n;
        var ahead = lips.Axis(Vector3.UnitZ);
        Vector3 side = lips.Axis(Vector3.UnitX), up = lips.Axis(Vector3.UnitY);
        for(var i = 0; i < n && air.Room(); i++) {
            var speed = air.Some(.34f, .60f) * (.5f + .5f * strength) * (vape ? 1.05f : 1);
            var way = ahead + side * air.Some(-.17f, .17f) + up * air.Some(-.16f, .12f);
            var early = air.Some(0, dt);
            air.Add(new SmokeAir.Puff {
                Who = who, At = lips.At + (ahead * .012f + side * air.Some(-.006f, .006f)) * scale + way * speed * early, Go = way * speed * scale, Age = early, Life = vape ? air.Some(3.6f, 6.2f) : air.Some(2.7f, 4.6f),
                From = air.Some(.010f, .016f) * scale, To = (vape ? air.Some(.24f, .42f) : air.Some(.15f, .27f)) * scale, Thick = (vape ? .36f : .27f) * air.Some(.35f, 1.5f), Grow = .72f, Turn = air.Some(0, MathF.Tau), Spin = air.Some(-.24f, .24f),
                Own = air.Some(0, 60), Stretch = air.Some(.85f, 1.15f), Light = air.Some(.94f, 1.08f), Rise = .016f, Drag = air.Some(1.2f, 1.8f), Sway = .034f, Tile = air.Chance.Next(4) == 0 ? 12 + air.Chance.Next(3) : air.Chance.Next(8),
            });
        }
    }

    /// <summary>Bubbles up the inside of a glass, near its side.</summary>
    private void Fizz(Smoker from, RpItem item, float dt) {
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
            var a = air.Some(0, MathF.Tau);
            var z = floor + (top - floor) * MathF.Pow(air.Chance.NextSingle(), 1.8f) * .8f;
            var r = p.Rig.Surface(1).r + .0012f + p.Rig.Shell + .0004f;
            fizz.Add((new Vector3(MathF.Cos(a) * r, MathF.Sin(a) * r, z), 0, 6, air.Some(.0006f, .0015f)));
        }
    }

    // ---------------------------------------------------------------- drawn

    private static readonly float JetGlow = EffectSprite.Colour(new(.30f, .50f, 1)), JetHeart = EffectSprite.Colour(new(.75f, .90f, 1));

    private sealed class FarFirst : IComparer<SmokePuff> {
        internal Vector3 Eye;
        public int Compare(SmokePuff a, SmokePuff b) => Vector3.DistanceSquared(b.At, Eye).CompareTo(Vector3.DistanceSquared(a.At, Eye));
    }

    /// <summary>Glows where it burns. (Sparks have a light of their own: RpFireworks.cs)</summary>
    private static bool Embers(Prop p) => p.Lit && p.Rig.Kind is not ("firework" or "sparkler");

    // (what somebody else has in it: a sparkler's trail, bubbles over a kart)
    private readonly List<(Func<bool> Any, Func<SmokePuff[], int, Vector3, int> Drawn)> besides = new();
    internal void Also(Func<bool> any, Func<SmokePuff[], int, Vector3, int> drawn) => besides.Add((any, drawn));
    internal bool AnyBesides { get { foreach(var one in besides) if(one.Any()) return true; return false; } }

    /// <summary>All that's in the air, the furthest first, to be drawn.</summary>
    /// <param name="on">Smoke's on. (Off: there's still what a pour splashes.)</param>
    /// <param name="strips">A pour far off (PropPours.cs): drawn with it.</param>
    /// <param name="soap">And soap bubbles.</param>
    internal void Draw(bool on, List<SmokePuff> strips, PropSoap soap) {
        var overlay = picture.Overlay;
        var fizz = 0;
        foreach(var from in smokers.Values) fizz += from.Fizz.Count;
        var alight = false;
        var rests = picture.SmokeRests();
        PropScene.JetDrawn = on && picture.Drawn() && !rests;   // (not drawn: the torch's own flame, on its model)
        if(on) foreach(var item in seen.Props.All) alight |= item.Shown && (item.P.Flame > .01f || Embers(item.P));
        if(rests || air.Count == 0 && strips.Count == 0 && fizz == 0 && !alight && !soap.Any && !AnyBesides || !CameraPosition(out var camera)) { overlay.Hide(OverlayLayer.Smoke); return; }
        var now = Environment.TickCount64;
        if(!picture.GhostHostReady(now, PictureFor.Effect)) return;
        var puffs = spare[turn = (turn + 1) % spare.Length];
        var anchor = air.Count > 0 ? air.All[0].At : strips.Count > 0 ? strips[0].At : camera;
        var n = 0;
        foreach(var strip in strips) if(n < SmokeMost) puffs[n++] = strip with { At = strip.At - anchor };
        foreach(var item in seen.Props.All) if(smokers.TryGetValue(item.P.Id, out var from)) foreach(var b in from.Fizz) {
            if(n >= SmokeMost) break;
            var at = PropsSeen.On(item, b.At);
            if(n == 0 && air.Count == 0) anchor = at;
            puffs[n++] = new SmokePuff { At = at - anchor, Size = b.Size * item.P.Size, Thick = .9f * Math.Clamp(b.Age * 8, 0, 1), Tile = 15, Stretch = 1, Light = 1.25f };
        }
        if(alight) foreach(var item in seen.Props.All) {
            if(!item.Shown || n > SmokeMost - 4 || item.P.Flame <= .01f && !Embers(item.P)) continue;
            // (where it burns: down to where a cigarette's got to, the coals of a hookah - that has no tip)
            var tip = PropsSeen.On(item, PropScene.CatchAt(item.P));
            if(n == 0 && air.Count == 0) anchor = tip;
            Flames(puffs, ref n, item, tip, anchor, camera);
        }
        foreach(ref readonly var s in air.All) {
            if(n >= SmokeMost) break;
            var (size, thick) = SmokeAir.At(s);
            if(thick < .004f) continue;
            var (turned, stretch) = SmokeAir.DrawnOut(s, camera, size);
            puffs[n++] = new SmokePuff { At = s.At - anchor, Size = size, Thick = thick, Turn = turned, Tile = s.Tile, Own = s.Own, Stretch = stretch, Light = s.Light, Hot = s.Hot };
        }
        if(on) n = soap.Drawn(puffs, n, anchor);
        foreach(var one in besides) n = one.Drawn(puffs, n, anchor);
        var view = OverlayView();
        var screen = picture.View();
        if(view is { } through) n = SmokeFit.Fits(puffs, n, anchor, through, screen.X < 1 ? SmokeFit.Screens : SmokeFit.ScreensFor(screen));
        farFirst.Eye = camera - anchor;
        Array.Sort(puffs, 0, n, farFirst);
        if(n == 0) overlay.Hide(OverlayLayer.Smoke); else overlay.Show(OverlayLayer.Smoke, new SmokeFrame(puffs, n, anchor, air.Time, now, view));
    }

    /// <summary>A flame, the light off it - and a cigarette's end, brighter on a drag.</summary>
    private void Flames(SmokePuff[] puffs, ref int n, RpItem item, Vector3 tip, Vector3 anchor, Vector3 camera) {
        var (p, time) = (item.P, air.Time);
        var view = SafeNormal(camera - tip, Vector3.UnitZ);
        if(p.Flame > .01f && p.Rig.Jet.Length == 3) {
            // (a torch: roaring out of its nozzle, blue, and its light on what's near)
            var way = SafeNormal(Vector3.Transform(new Vector3(p.Rig.Jet), item.DrawnTurn), Vector3.UnitZ);
            var (aimed, tile) = EffectSprite.Aim(way);
            var roar = 1 + .05f * MathF.Sin(time * 47) + .04f * MathF.Sin(time * 83);
            var far = .085f * p.Size * (.25f + .75f * p.Flame);
            puffs[n++] = new SmokePuff { At = tip - anchor, Size = .0135f * p.Size, Thick = MathF.Min(1, p.Flame * 1.4f), Turn = aimed, Tile = tile, Own = p.Id % 50, Stretch = far * (1 + .3f * (roar - 1)), Light = 1, Hot = 6 };
            puffs[n++] = new SmokePuff { At = tip + way * (far * .30f) + view * .010f - anchor, Size = .085f * p.Size, Thick = .55f * p.Flame * roar, Own = JetGlow, Stretch = 1, Light = 1, Hot = 2 };
            puffs[n++] = new SmokePuff { At = tip + way * (far * .12f) + view * .006f - anchor, Size = .020f * p.Size, Thick = .9f * p.Flame * roar, Own = JetHeart, Stretch = 1, Light = 1, Hot = 2 };
        } else if(p.Flame > .01f) {
            var went = smokers.TryGetValue(p.Id, out var burns) ? burns.Went : Vector3.Zero;
            var across = SafeNormal(Vector3.Cross(Vector3.UnitY, view), Vector3.UnitX);
            var flicker = 1 + .09f * MathF.Sin(time * 23) + .07f * MathF.Sin(time * 41 + 1);
            puffs[n++] = new SmokePuff { At = tip - anchor, Size = .0165f * p.Size * (.55f + .45f * p.Flame) * (1 + .04f * MathF.Sin(time * 17)), Thick = p.Flame, Turn = Math.Clamp(-1.6f * Vector3.Dot(went, across), -.9f, .9f), Own = p.Id % 50, Stretch = 1, Light = 1, Hot = 1 };
            puffs[n++] = new SmokePuff { At = tip + Vector3.UnitY * (.018f * p.Size) + view * .012f - anchor, Size = .135f * p.Size, Thick = .50f * p.Flame * flicker, Stretch = 1, Light = 1, Hot = 2 };
        }
        if(Embers(p)) puffs[n++] = new SmokePuff { At = tip + view * (.004f * p.Size) - anchor, Size = (p.Rig.Kind == "hookah" ? .026f : .010f) * p.Size, Thick = (.34f + .32f * p.Action) * (1 + .10f * MathF.Sin(time * 5 + p.Id)), Stretch = 1, Light = 1, Hot = 2 };
    }
}
