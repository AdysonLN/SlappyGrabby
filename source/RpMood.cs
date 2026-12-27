using System;
using System.Numerics;

namespace GrabbySlappy;

// Your own screen after a few drinks, a joint, too much coffee (PictureFrames.cs: what draws it): off by itself in a fight, a duty, a cutscene. The
// camera's never moved; what the mouse is on is looked up where it's seen.
/// <param name="GhostHostReady">May it be drawn there now. (ms; the gate's name, tests/OverlayGate goes by it)</param>
/// <param name="sways">Seconds, the same on every screen.</param>
internal sealed class TipsyScreen(Settings config, Tipsiness tipsiness, PassedOut passedOut, DpsSounds sounds, Overlay overlay, OverlayGate picture, TipsyScreen.Around around, Func<long, PictureFor, bool> GhostHostReady, Func<double> sways) {
    /// <param name="ThroughPhone">What you see is what the phone's camera sees, a selfie or the way it points: that's had nothing to drink.</param>
    /// <param name="InCutscene">...with the game's own windows gone.</param>
    internal readonly record struct Around(Func<nint> Me, Func<bool> ThroughPhone, Func<bool> InCutscene);

    private readonly RpCaffeine.Edge edge = new();
    private float drunk, high, wired, shut, focus = 4;
    private double from;
    private (float Drunk, float High, float Time, Vector2 Shiver)? shown;

    /// <summary>When it came on (clock's seconds): the ears go by the same.</summary>
    internal double From => from;

    /// <summary>(The UI, every frame, after Tipsiness.)</summary>
    internal void Update(float dt) {
        var off = !config.Enabled || tipsiness.Off || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] || around.InCutscene() || picture.Screen.On(Environment.TickCount64) || around.ThroughPhone();
        float toDrunk = off ? 0 : MathF.Min(tipsiness.Drunk, 1) * Math.Clamp(config.RpScreenDrunk, 0, 1), toHigh = off ? 0 : tipsiness.High * Math.Clamp(config.RpScreenHigh, 0, 1);
        var k = 1 - MathF.Exp(-MathF.Min(dt, .1f) / (off ? .25f : 1.4f));
        drunk += (toDrunk - drunk) * k;
        high += (toHigh - high) * k;
        if(toDrunk <= 0 && drunk < .004f) drunk = 0;
        if(toHigh <= 0 && high < .004f) high = 0;
        var jitters = Wired(dt, off);
        // (hardly there: nothing's drawn, so nothing's paid for)
        var faint = off ? default : passedOut.Screen;
        var much = Math.Clamp(config.RpScreenOut, 0, 1);
        var me = around.Me();
        if(drunk < .02f && high < .02f && faint.Blur < .01f && !jitters.Any || me == 0 || !CameraPosition(out var camera) || !Root(me, out var mine, out _, out var size)) {
            shown = null;
            overlay.Hide(OverlayLayer.Mood);
            return;
        }
        var now = Environment.TickCount64;
        if(!GhostHostReady(now, PictureFor.Effect)) { shown = null; return; }   // (nothing bent on the screen: the mouse is where it is)
        var time = clock.Elapsed.TotalSeconds;
        if(shown == null) from = time;
        var t = (float)(time - from);
        // (what's looked at: your target, else yourself)
        var near = mine + new Vector3(0, 1.35f * size.Y, 0);
        var on = Targets.Target is { } target && target.Address != me && Presence.Has(target.Address) ? target.Position + new Vector3(0, 1.35f, 0) : near;
        focus += (Math.Clamp(Vector3.Distance(camera, on), .5f, 40) - focus) * (1 - MathF.Exp(-MathF.Min(dt, .1f) * 3));
        // (lids: only once there's a lot in you, never all the way shut)
        var toShut = drunk > .5f ? Math.Clamp((RpTipsy.Body(sways(), (uint)tipsiness.Seed, MathF.Min(tipsiness.Drunk, 1), 0).Lids - .42f) / .5f, 0, 1) * .5f * Math.Clamp((drunk - .5f) / .3f, 0, 1) : 0;
        shut += (toShut - shut) * (1 - MathF.Exp(-MathF.Min(dt, .1f) * 6));
        shown = (jitters.Drunk, jitters.High, t, jitters.Shiver);
        overlay.Show(OverlayLayer.Mood, new ScreenMood(jitters.Drunk, jitters.High, t, focus, MathF.Max(shut * (1 - .6f * wired), faint.Shut * much), config.RpScreenCalm ? 1 : 0, near, now, OverlayView(), faint.Blur * much, faint.Dark * much, jitters));
    }

    /// <summary>Too much coffee: what it does by itself, and what it leaves of the drink.</summary>
    private RpCaffeine.Screen Wired(float dt, bool off) {
        var to = off ? 0 : tipsiness.Wired;
        wired += (to - wired) * (1 - MathF.Exp(-MathF.Min(dt, .1f) / (off ? .25f : 1.4f)));
        if(to <= 0 && wired < .004f) wired = 0;
        var seen = edge.Step(dt, clock.Elapsed.TotalSeconds, (uint)tipsiness.Seed, wired, config.RpScreenCaffeine, drunk, high, (RpCaffeine.Looks)config.RpCaffeineLooks, config.RpScreenCalm);
        // (your heart, in your own ears only: with each beat that's seen, quietly)
        if(!off && edge.Beats > .02f) sounds.Heart(.10f + .16f * edge.Beats);
        return seen;
    }

    /// <summary>Where the mouse is in the world as it's drawn: through the same bend as the picture.</summary>
    internal Vector2 Mouse(Vector2 mouse) {
        if(shown is not { } m || config.RpScreenCalm) return mouse;
        var viewport = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
        var uv = (mouse - viewport.Pos) / viewport.Size;
        if(!(uv.X is >= 0 and <= 1 && uv.Y is >= 0 and <= 1)) return mouse;
        var to = new Aftertouch.Render.MoodFrame { Drunk = m.Drunk, High = m.High, Quake = m.Shiver, Time = m.Time, Focus = 1, Near = default, ViewProjection = default }
            .Source(uv, viewport.Size.X / MathF.Max(viewport.Size.Y, 1));
        return float.IsFinite(to.X + to.Y) ? viewport.Pos + to * viewport.Size : mouse;
    }
}
