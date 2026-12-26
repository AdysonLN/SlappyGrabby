using System;

namespace GrabbySlappy;

// Too much: how it comes to passing out, what's between that and waking up again. No game in here, only time and how drunk.
internal sealed class RpSleepy {
    internal enum Stage : byte { Awake, Going, Out, Waking }
    internal const float From = 1.7f;                      // (how drunk before it starts: "Gone". Some 1.6 bottles of vodka, and it's a while in coming: two)
    private const float WaveIn = 1.15f, WaveLong = 2.7f;   // (seconds: a wave's top, and all of it)
    private const float RestAfter = 120;                   // (seconds awake again before it comes back)
    internal const float OutFor = 60;                      // (seconds, from the moment they go down, till they may get up)
    private const float Shaken = 4;                        // (seconds of being shaken awake: that's all of it)
    internal Stage Now { get; private set; }
    /// <summary>0 to 1: at 1 it's over.</summary>
    internal float Tired { get; private set; }
    /// <summary>Seconds in this stage.</summary>
    internal float For { get; private set; }
    private float wave = -1, waveSize, next = 20, fought, rest, down;
    private int waves;

    /// <summary>Seconds till they may get up. 0: whenever they like.</summary>
    internal float Left => Now is Stage.Going or Stage.Out ? MathF.Max(0, OutFor - down) : 0;
    /// <summary>How fast it comes: seconds from fine to gone, standing about.</summary>
    internal static float Takes(float drunk) => 120 * MathF.Pow(25f / 120, Math.Clamp((drunk - From) / (2 - From), 0, 1));
    private static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
    /// <summary>The wave there is right now, 0 to 1: the eyes go, the knees too.</summary>
    internal float Wave => Now != Stage.Awake || wave < 0 ? 0 : waveSize * (wave < WaveIn ? Ease(wave / WaveIn) : 1 - Ease((wave - WaveIn) / (WaveLong - WaveIn)));

    /// <param name="drunk">0 to 2, as RpTipsy has it.</param>
    /// <param name="may">Off, a fight, a duty: nothing comes on, and whoever's out gets up.</param>
    /// <param name="moves">A movement key's held.</param>
    /// <param name="sits">Sitting or leaning on something: it comes on quicker.</param>
    /// <param name="wakes">Shaken by someone, so many seconds of it this frame: sooner over.</param>
    /// <param name="falls">How long going down takes, and getting up.</param>
    internal void Step(float dt, float drunk, bool may, bool moves, bool sits, float wakes, float falls, float rises) {
        Go(dt, drunk, may, moves, sits, wakes, falls, rises);
        // (whichever way it goes from one to the next: gone over to, never in one go)
        var to = Screen(falls, rises); var k = 1 - MathF.Exp(-dt * 5);
        Shown = new(Shown.Blur + (to.Blur - Shown.Blur) * k, Shown.Dark + (to.Dark - Shown.Dark) * k, Shown.Shut + (to.Shut - Shown.Shut) * k);
        if(to == default && Shown.Blur + Shown.Dark + Shown.Shut < .003f) Shown = default;
    }
    private void Go(float dt, float drunk, bool may, bool moves, bool sits, float wakes, float falls, float rises) {
        For += dt;
        rest = MathF.Max(0, rest - dt);
        switch(Now) {
            case Stage.Awake:
                if(!may || drunk < From || rest > 0) { Tired = MathF.Max(0, Tired - dt / (may ? 45 : 4)); if(wave >= 0) wave = (wave += dt) > WaveLong ? -1 : wave; return; }
                Tired = Math.Clamp(Tired + dt / Takes(drunk) * (moves ? .5f : sits ? 1.25f : 1) - wakes * .15f, 0, 1);
                if(wave >= 0) {
                    // (fought off: a key pressed in it, once. It buys time, it doesn't save anyone)
                    if(moves && fought <= 0 && Tired < 1) { fought = 1; Tired = MathF.Max(0, Tired - .045f); wave = MathF.Max(wave, WaveIn); }
                    wave += dt * (fought > 0 ? 1.8f : 1);
                    if(Tired >= 1 && wave >= WaveIn - .1f && waveSize > .95f) { To(Stage.Going); return; }
                    if(wave > WaveLong) wave = -1;
                    return;
                }
                next -= dt;
                if(Tired >= 1 || Tired > .3f && next <= 0) {
                    var far = Math.Clamp((Tired - .3f) / .7f, 0, 1);
                    waveSize = Tired >= 1 ? 1 : .35f + .55f * far;
                    (wave, fought) = (0, 0);
                    // (closer together the nearer it is, never quite the same time apart)
                    next = Math.Clamp(Takes(drunk) * (.20f - .12f * far), 4, 60) * (.8f + .4f * RpTipsy.Hash((uint)++waves * 7919));
                }
                return;
            case Stage.Going:
                if(!may) { To(Stage.Waking); return; }
                down += dt;
                if(For >= falls) To(Stage.Out);
                return;
            case Stage.Out:
                // (never up by themselves: they say so, once it's over - RpOutBubble.cs. A fight, a duty: that gets anyone up)
                down += dt + wakes * OutFor / Shaken;
                if(!may) To(Stage.Waking);
                return;
            default:
                if(For >= rises) { To(Stage.Awake); Tired = 0; rest = RestAfter; next = 20; wave = -1; }
                return;
        }
    }
    /// <summary>Down, now: because they say so.</summary>
    internal void GoNow() { if(Now == Stage.Awake) To(Stage.Going); }
    /// <summary>Up. False: not yet.</summary>
    internal bool GetUp() { if(Now != Stage.Out || Left > 0) return false; To(Stage.Waking); return true; }
    internal void Clear() { Now = Stage.Awake; For = Tired = rest = down = 0; wave = -1; next = 20; Shown = default; }
    private void To(Stage stage) { Now = stage; For = 0; if(stage == Stage.Going) down = 0; }

    // ---------------------------------------------------------------- your own screen

    /// <summary>How it looks from in there. Blur, Dark: 0 to 1. Shut: the lids, 0 open. Slow all of it: nothing on it ever flashes.</summary>
    internal readonly record struct View(float Blur, float Dark, float Shut);
    internal View Shown { get; private set; }
    private View Screen(float falls, float rises) {
        switch(Now) {
            case Stage.Awake: { var w = Wave; return new(.80f * w, .62f * w, .55f * w * w); }
            case Stage.Going: {
                // the wave that did it, held; the lids drop, come up half way once, and that's it
                var half = Ease((For - 1.1f) / .5f) * (1 - Ease((For - 1.9f) / .6f));
                return new(.80f + .20f * Ease(For / 1.2f), .62f + .33f * Ease((For - .8f) / 2), MathF.Max(.55f, Ease((For - .25f) / .7f)) * (1 - .55f * half));
            }
            case Stage.Out: {
                // black - but every so often the eyes come open a crack: lights, someone's shape
                var n = MathF.Floor(For / 11); var t = For - n * 11 - 5; var crack = n > 0 || t > 0 ? Ease(t / 1.1f) * (1 - Ease((t - 2.2f) / 1.3f)) : 0;
                return new(1, .95f - .33f * crack, 1 - .42f * crack);
            }
            default: {
                // open, shut again, open: and it takes a while to come clear
                var open = .45f * Ease(For / 1.0f) * (1 - .8f * Ease((For - 1.5f) / .6f) * (1 - Ease((For - 2.2f) / .6f))) + .55f * Ease((For - 2.4f) / 1.6f);
                return new(1 - Ease((For - 1.2f) / MathF.Max(rises - 1.2f, 1)), .95f * (1 - Ease((For - .3f) / MathF.Max(rises * .8f, 1))), 1 - open);
            }
        }
    }
}
