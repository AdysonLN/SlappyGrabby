using System;
using System.Numerics;

namespace GrabbySlappy;

// A drunk's feet, over whatever the game's playing: a walk, a run, an idle, an emote. It's told by the feet themselves, not by a list of
// animations - so modded ones count too. Only how you're drawn: where you are, and where you go, stay the game's.
internal sealed class RpTipsyWalk {
    internal enum Gait { Still, Walk, Run, Busy, Down }                   // (Busy: standing there with the feet at something, an emote. Down: sat, lying, off the ground)
    internal struct Foot { public Vector3 Off, From, To; public bool Up; public float Since, Lasts, Lift, Low, Swing; public Vector3 Was; }

    internal readonly Foot[] Feet = new Foot[2];                          // (0 left. Off: moved by, world metres)
    internal Gait Now { get; private set; } = Gait.Still;
    internal Vector3 Hips { get; private set; }                           // (world metres)
    internal float Yaw { get; private set; }                              // (radians: turned to where the feet go)
    internal float Drop { get; private set; }                             // (radians: the hip on the side that's in the air, down)
    /// <summary>How much of the standing sway goes with it: the hips', and the chest's and head's.</summary>
    internal float HipShare { get; private set; } = 1;
    internal float TopShare { get; private set; } = 1;
    private Vector3 rootWas, side = Vector3.UnitX; private float speed, flight, quiet, weave, tall; private bool known; private int steps, cross = -10;

    private static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * x * (x * (6 * x - 15) + 10); }
    private static float Weave(double t, uint seed) => .72f * RpTipsy.Drift(t * .42, seed + 71) + .34f * RpTipsy.Drift(t * .95 + 5, seed + 72);

    /// <param name="root">Where the game has you; turn: which way.</param>
    /// <param name="left">The ankles as the game's animation has them this frame (off the root, its own frame, metres). hips: the same.</param>
    /// <param name="upright">1: the chest stands up, 0: it's level.</param>
    internal void Step(float dt, double t, uint seed, float drunk, Vector3 root, Quaternion turn, Vector3 left, Vector3 right, Vector3 hips, float upright, float size = 1) {
        dt = Math.Clamp(dt, 1e-4f, .1f);
        var over = Math.Clamp(drunk - 1, 0, 1);                               // (past "Wasted")
        var much = (MathF.Pow(Math.Clamp(drunk, 0, 1), 1.15f) + .75f * over) * size;
        if(!known || Vector3.Distance(root, rootWas) > 3) { known = true; rootWas = root; Feet[0] = Feet[1] = new Foot { Low = 9, Swing = .4f }; Hips = default; weave = 0; }
        var go = (root - rootWas) / dt; go.Y = 0; rootWas = root;
        speed += (go.Length() - speed) * (1 - MathF.Exp(-dt * 10));
        if(go.Length() > .3f) side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, go));        // (to the left of the way you go)
        else if(speed < .2f) side = Vector3.Transform(Vector3.UnitX, turn);

        // --- which foot's down: low, and going back under you as fast as you go on (or still, if you are)
        Span<bool> down = stackalloc bool[2];
        var moves = 0f;
        for(var i = 0; i < 2; i++) {
            ref var f = ref Feet[i];
            var own = i == 0 ? left : right;
            var at = root + Vector3.Transform(own, turn);
            f.Low += (own.Y - f.Low) * (own.Y < f.Low ? 1 : 1 - MathF.Exp(-dt * .25f));           // (as low as it goes: the floor)
            var slides = f.Was == default ? 0 : new Vector2(at.X - f.Was.X, at.Z - f.Was.Z).Length() / dt;
            f.Was = at; moves = MathF.Max(moves, slides);
            var high = own.Y - f.Low;
            var most = (f.Up ? .030f : .050f) * size;
            down[i] = high < most && slides < MathF.Max(.35f * size, (f.Up ? .45f : .60f) * speed);
        }
        flight += ((!down[0] && !down[1] ? 1f : 0) - flight) * (1 - MathF.Exp(-dt * 3));
        quiet = moves < .25f * size ? quiet + dt : 0;
        tall = MathF.Max(tall * MathF.Exp(-dt * .02f), hips.Y);
        Now = upright < .55f || tall > 0 && hips.Y < .66f * tall ? Gait.Down : speed > .4f * size ? flight > (Now == Gait.Run ? .10f : .22f) ? Gait.Run : Gait.Walk : quiet > (Now == Gait.Busy ? .6f : 0) ? Gait.Still : Gait.Busy;

        // --- how far off the line the body is: slow, a little way ahead of the feet
        var wide = Now == Gait.Walk ? .23f : Now == Gait.Run ? .15f : 0;
        weave += (wide * much - weave) * (1 - MathF.Exp(-dt * 1.6f));
        var line = Weave(t, seed) * weave;

        for(var i = 0; i < 2; i++) {
            ref var f = ref Feet[i];
            var sgn = i == 0 ? 1f : -1f;
            var walks = Now is Gait.Walk or Gait.Run;
            if(walks) {
                if(!down[i] && !f.Up) {
                    // it's lifted: where it'll come down, worked out now - once, for the whole step
                    f.Up = true; f.Since = 0; f.Lasts = f.Swing; f.From = f.Off; steps++;
                    var k = seed * 53 + (uint)(int)(t * 3);
                    var out_ = (.028f + .045f * RpTipsy.Hash(k)) * much;                          // (feet wider apart, no two the same)
                    // (now and then one across the other, and the next one well out to catch it)
                    if(drunk > .5f && Now == Gait.Walk && steps - cross > 7 && RpTipsy.Hash(k + 9) < .35f) { cross = steps; out_ = -.13f * much; }
                    else if(steps == cross + 1) out_ = .13f * much;
                    var on = (RpTipsy.Hash(k + 5) - .5f) * .11f * much;                           // (long, short)
                    var way = speed > .01f ? go / MathF.Max(go.Length(), .01f) : default;
                    f.To = side * (Weave(t + f.Lasts + .22, seed) * weave + sgn * out_) + way * on;
                }
                if(f.Up) {
                    f.Since += dt;
                    var x = f.Since / MathF.Max(f.Lasts, .08f);
                    f.Off = Vector3.Lerp(f.From, f.To, Ease(x));
                    f.Lift = .012f * much * MathF.Sin(MathF.PI * MathF.Min(x, 1));
                    if(down[i] && f.Since > .06f) { f.Up = false; f.Swing += (Math.Clamp(f.Since, .12f, .8f) - f.Swing) * .5f; f.Lift = 0; }
                }
            } else {
                // standing: stood a bit wide; still off from the walk, or the hips gone too far over it - one foot's put right, then the other
                var want = Now == Gait.Still ? Vector3.Transform(Vector3.UnitX, turn) * (sgn * .030f * much) : default;
                // (can't stand still any more: a step this way, one back, never far from where the game has them)
                if(Now == Gait.Still && over > .02f) {
                    var n = (uint)(int)Math.Floor(t / (4.2 - .4 * MathF.Round(4 * over)));   // (in steps: a rate that went with it, times that clock, picked another spot every frame)
                     var far = (.05f + .15f * over) * RpTipsy.Hash(n * 7919u + seed * 13) * size; var (sn, cs) = MathF.SinCos(RpTipsy.Hash(n * 104729u + seed) * MathF.Tau);
                    want += new Vector3(cs, 0, sn) * far;
                }
                var other = Feet[1 - i];
                if(!f.Up && !other.Up && Vector3.Distance(f.Off, want) > .022f * size) { f.Up = true; f.Since = 0; f.Lasts = .34f + .10f * much; f.From = f.Off; f.To = want; }
                if(f.Up) {
                    f.Since += dt; var x = f.Since / f.Lasts;
                    f.Off = Vector3.Lerp(f.From, f.To, Ease(x)); f.Lift = .035f * size * MathF.Sin(MathF.PI * Math.Clamp(x, 0, 1)) * MathF.Min(1, Vector3.Distance(f.From, f.To) / .06f);
                    if(x >= 1) { f.Up = false; f.Lift = 0; f.Off = f.To; }
                }
            }
        }
        // the hips between them, on the line; never further than the legs give
        var mid = (Feet[0].Off + Feet[1].Off) / 2; mid.Y = 0;
        var hipsTo = Now is Gait.Walk or Gait.Run ? Vector3.Lerp(side * line, mid, .35f) : mid;
        Hips += (hipsTo - Hips) * (1 - MathF.Exp(-dt * 7));
        var ahead = (Weave(t + .25, seed) - Weave(t - .05, seed)) / .30f * weave;
        var yaw = Now is Gait.Walk or Gait.Run ? Math.Clamp(MathF.Atan2(ahead, MathF.Max(speed, .6f)), -.20f, .20f) : 0;
        Yaw += (yaw - Yaw) * (1 - MathF.Exp(-dt * 6));
        var drop = Now is Gait.Walk ? ((down[0] ? 0 : 1) - (down[1] ? 0 : 1)) * .055f * much : 0;
        Drop += (drop - Drop) * (1 - MathF.Exp(-dt * 9));
        // what of the standing sway goes on top
        var (h, c) = Now switch { Gait.Still => (1f, 1f), Gait.Walk => (0f, 1.25f), Gait.Run => (0f, .8f), Gait.Busy => (.35f, .7f), _ => (0f, .7f) };
        if(upright < .3f) c = 0;
        HipShare += (h - HipShare) * (1 - MathF.Exp(-dt * 3)); TopShare += (c - TopShare) * (1 - MathF.Exp(-dt * 3));
    }
}
