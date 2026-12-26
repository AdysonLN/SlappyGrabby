using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

// The air the props' smoke is in: puffs - smoke, steam, sparks, ash, drops - each a flat picture turned to the camera, let go of one after another and carried
// by the same air. Whoever lets go of them: PropSmoke.cs, PropSteam.cs, PropSparks.cs, PropSoap.cs, PropPours.cs. No game in here.
internal sealed class SmokeAir(Random chance) {
    internal struct Puff { public Vector3 At, Go; public float Age, Life, From, To, Thick, Turn, Spin, Own, Stretch, Light, Rise, Drag, Sway, Grow; public int Tile, Hot; public Vector3 Along; public long Who; }   // (Along: a stretch of a thread drawn out by someone moving, half of it; Who: whose breath)
    private struct Walk { public Vector3 Was, By, Head; public float Size; public bool Had; }   // (someone on the move: how fast; the middle of their head)

    private readonly List<Puff> puffs = new();
    private readonly Dictionary<long, Walk> walks = new();

    /// <summary>Chance, for all that's in it.</summary>
    internal Random Chance => chance;
    /// <summary>Goes on as long as there's something to it (seconds, round again after an hour).</summary>
    internal float Time { get; private set; }
    internal int Count => puffs.Count;
    /// <summary>All there are, to be drawn.</summary>
    internal ReadOnlySpan<Puff> All => CollectionsMarshal.AsSpan(puffs);

    internal float Some(float from, float to) => from + (to - from) * chance.NextSingle();
    /// <summary>There's room for one more, and that many after it.</summary>
    internal bool Room(int besides = 0) => puffs.Count < SmokeMost - besides;
    internal void Add(in Puff puff) => puffs.Add(puff);

    internal void Forget(long who) => walks.Remove(who);
    internal void Clear() {
        puffs.Clear();
        walks.Clear();
    }

    /// <summary>A moment on.</summary>
    /// <param name="seen">Who's about in it: their breath goes with them a while. Null: nobody breathes any out.</param>
    internal void Step(float dt, PropsSeen? seen) {
        Time = (Time + dt) % 3600;
        if(seen != null) Walks(seen, dt);
        Age(puffs, dt, Time, walks);
    }

    /// <summary>How fast everyone who has something is going.</summary>
    private void Walks(PropsSeen seen, float dt) {
        var known = seen.LipsKnown();
        foreach(var who in known) if(seen.LipsOf(who) is { } mouth) walks[who] = On(walks.GetValueOrDefault(who), mouth.Lips, mouth.Scale, dt);
        if(walks.Count > known.Count) foreach(var who in walks.Keys) if(seen.LipsOf((nint)who) == null) walks.Remove(who);
    }

    private static Walk On(Walk w, SlappyProps.Pose lips, float scale, float dt) {
        var by = w.Had && dt > 1e-4f ? (lips.At - w.Was) / dt : Vector3.Zero;
        // (put somewhere else: that's no walking)
        if(!float.IsFinite(by.LengthSquared()) || by.Length() > 25) by = w.By = Vector3.Zero;
        return new Walk { Was = lips.At, By = Vector3.Lerp(w.By, by, 1 - MathF.Exp(-dt * 12)), Head = lips.At + lips.Axis(new Vector3(0, .05f, -.085f)) * scale, Size = scale, Had = true };
    }

    /// <summary>Every puff a moment on: carried up, slowed, swayed by the same air as those by it, grown, gone.</summary>
    private static void Age(List<Puff> all, float dt, float time, Dictionary<long, Walk> walks) {
        var kept = 0;
        for(var i = 0; i < all.Count; i++) {
            var s = all[i];
            s.Age += dt;
            if(s.Age >= s.Life || !float.IsFinite(s.At.LengthSquared())) continue;
            var a = s.At;
            var up = Math.Clamp(s.Age * .9f - .1f, 0, 1);   // (a thread's straight at first)
            var air = new Vector3(MathF.Sin(a.Y * 17 - time * 1.1f + a.Z * 3) + .7f * MathF.Sin(a.Y * 37 - time * 1.8f + s.Own * .012f), .35f * MathF.Sin(a.X * 9 + time * .6f),
                MathF.Cos(a.Y * 14 - time * .9f + a.X * 3) + .7f * MathF.Cos(a.Y * 33 - time * 1.6f + s.Own * .012f));
            s.Go = s.Go * MathF.Exp(-s.Drag * dt) + (air * (s.Sway * up) + Vector3.UnitY * s.Rise) * dt;
            s.At += s.Go * dt;
            // (breathed out by someone who's going somewhere: along with them, out ahead of their face - then left behind, round
            // their head, never through it)
            if(s.Who != 0 && walks.TryGetValue(s.Who, out var walk) && walk.By.Length() is var pace && pace > .3f) {
                var with = 1 - SmoothStep(Math.Clamp((s.Age - .55f) / 1.1f, 0, 1));
                s.At += walk.By * (with * dt);
                var way = walk.By / pace;
                var off = s.At - walk.Head;
                var along = Vector3.Dot(off, way) / (.30f * walk.Size);
                if(with < 1 && along is > -1 and < 1) {
                    var beside = off - way * Vector3.Dot(off, way);
                    // (to one side or the other or over it, each its own way: under it there's the rest of them)
                    var (over, across) = MathF.SinCos((.12f + .76f * (s.Own * 1.618f % 1)) * MathF.PI);
                    var side = SafeNormal(Vector3.Cross(Vector3.UnitY, way), Vector3.UnitX) * across + Vector3.UnitY * over;
                    var room = .20f * walk.Size * MathF.Sqrt(1 - along * along) - Vector3.Dot(beside, side);
                    if(room > 0) s.At += side * (room * MathF.Min(1, (1 - with) * 5) * MathF.Min(1, pace - .3f));
                }
            }
            s.Turn += s.Spin * dt;
            all[kept++] = s;
        }
        all.RemoveRange(kept, all.Count - kept);
    }

    /// <summary>How a puff's turned to the camera and how long it is: a stretch of a drawn-out thread lies along it.</summary>
    internal static (float Turn, float Stretch) DrawnOut(in Puff s, Vector3 camera, float size) {
        var own = 1 + (s.Stretch - 1) * MathF.Min(1, s.Age * 2);
        if(s.Along == Vector3.Zero) return (s.Turn, own);
        var view = SafeNormal(camera - s.At, Vector3.UnitZ);
        var right = SafeNormal(Vector3.Cross(Vector3.UnitY, view), Vector3.UnitX);
        float x = Vector3.Dot(s.Along, right), y = Vector3.Dot(s.Along, Vector3.Cross(view, right));
        var half = MathF.Sqrt(x * x + y * y);
        var share = StretchShare(half, size);   // (hardly longer than it's wide by now: as any)
        return (half < 1e-5f ? s.Turn : SwingBetween(s.Turn, s.Turn + SwingHalf(MathF.Atan2(-x, y) - s.Turn), share), own + ((half * StretchOver + size) / size - own) * share);
    }
    internal const float StretchOver = 1.6f;               // (each a little over into the one before it)
    internal static float StretchShare(float half, float wide) => Math.Clamp(half / wide * 1.6f - .4f, 0, 1);
    // (a stretch has no front: half a turn's none)
    private static float SwingHalf(float a) => a - MathF.PI * MathF.Round(a / MathF.PI);

    /// <summary>How big and how thick a puff is at its age.</summary>
    internal static (float Size, float Thick) At(in Puff s) {
        var t = Math.Clamp(s.Age / s.Life, 0, 1);
        var size = s.From + (s.To - s.From) * MathF.Pow(t, s.Grow);
        var there = (s.Along == Vector3.Zero ? Math.Clamp(s.Age / .07f, 0, 1) : 1) * MathF.Pow(1 - t, 1.25f) * (1 - .45f * t);
        return (size, s.Thick * there);
    }
}
