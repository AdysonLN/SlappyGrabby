using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// Come in your butthole: your belly swells with it - a bit more each time, up to full - and stays that way till you
// push it out (the heart's Push out), going down slowly by itself otherwise. Swollen on the lower spine bone, the way
// the belly's depth swelling is (Jiggle.cs). Sent along: the others see yours, you see theirs.
internal sealed class Bellies(Action<nint, double, float> jiggleFill, Settings mainConfig, Pairs pairs) {
    private const float BellyFillEach = 0.45f;      // (each time: this much of full)
    internal const float BellyFillMost = 0.22f;     // (full: this much wider forward)
    private const float BellyFillDrains = 900f;     // (s: full to empty by itself)
    private volatile float bellyFillWant;           // (yours: how full, 0..1)
    private readonly Dictionary<nint, float> bellyShown = ByAddress.Map<float>();   // (the bone update's: as it looks now, eased)

    /// <summary>What's sent of yours (in steps, not every little bit).</summary>
    internal float BellyFillSent(Settings config) => config.BellyFills ? MathF.Round(bellyFillWant * 20f) / 20f : 0f;

    internal void BellyFillAdd(Settings config) {
        if(!config.BellyFills || SelfLalafell) return;
        bellyFillWant = MathF.Min(1f, bellyFillWant + BellyFillEach);
    }

    internal void BellyFillEmpty() => bellyFillWant = 0f;

    /// <summary>(Render, before the jiggle.) Each belly that's full - eased to how full it is, handed to the jiggle.</summary>
    internal void ApplyBellyFill() {
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        var now = clock.Elapsed.TotalSeconds;
        var me = SelfActor()?.Address ?? 0;
        ApplyYou(me, mainConfig.BellyFills, dt, now);
        foreach(var remote in pairs.All)
            if(remote.Owner != me) ApplyPair(remote.Owner, remote.Body.BellyFill, dt, now);
        Finish();
    }

    private void ApplyYou(nint me, bool fills, float dt, double now) {
        if(bellyFillWant > 0f) bellyFillWant = MathF.Max(0f, bellyFillWant - dt / BellyFillDrains);
        if(me != 0 && (bellyFillWant > 0f || bellyShown.ContainsKey(me))) BellyEase(me, fills ? bellyFillWant : 0f, dt, now);
    }

    private void ApplyPair(nint actor, float fill, float dt, double now) {
        if(actor != 0 && (fill > 0f || bellyShown.ContainsKey(actor)) && Presence.Has(actor))
            BellyEase(actor, fill, dt, now);
    }

    private void Finish() => ByAddress.MakeRoom(bellyShown, 32);

    private void BellyEase(nint actor, float want, float dt, double now) {
        if(DrawnLalafell(actor)) want = 0f;
        bellyShown.TryGetValue(actor, out var shown);
        // (swells over a couple of seconds - goes down slower, pushed out)
        shown += (want - shown) * (1 - MathF.Exp(-dt * (want > shown ? 1.2f : 0.35f)));
        if(want <= 0f && shown < 0.002f) {
            bellyShown.Remove(actor);
            jiggleFill(actor, now, 0f);
            return;
        }
        bellyShown[actor] = shown;
        jiggleFill(actor, now, shown);   // (kept going while it's full)
    }
}
